using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace LwcRavens;

internal sealed class RavenBanterBank
{
    private const int FeedbackLimit = 128 * 1024;
    private const string EmbeddedBank = "LwcRavens.Reference.RavenBanterBank.json";
    private readonly Dictionary<string, Category> routes = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Route, string ExampleRoute), Queue<Exchange>> rotations = new();
    private readonly Dictionary<(string Route, string ExampleRoute), string> lastExamples = new();
    private readonly string feedbackPath;
    private readonly Action<string> warn;
    private readonly Random shuffle = new();
    private Feedback[] feedback = Array.Empty<Feedback>();
    private DateTime nextFeedbackRead;
    private (long Bytes, DateTime Modified)? feedbackStamp;
    private bool warned;

    internal sealed class Exchange
    {
        public string Id { get; set; } = "";
        public string Hugin { get; set; } = "";
        public string Munin { get; set; } = "";
    }

    internal sealed class Category
    {
        public string Key { get; set; } = "";
        public string[] Routes { get; set; } = Array.Empty<string>();
        public string Delivery { get; set; } = "";
        public string Proves { get; set; } = "";
        public string Boundary { get; set; } = "";
        public Exchange[] Exchanges { get; set; } = Array.Empty<Exchange>();
    }

    private sealed class BankFile
    {
        public int Version { get; set; }
        public Category[] Categories { get; set; } = Array.Empty<Category>();
    }

    private sealed class Feedback
    {
        public string Id { get; set; } = "";
        public string Route { get; set; } = "";
        public string Decision { get; set; } = "";
        public string ExampleId { get; set; } = "";
        public string Hugin { get; set; } = "";
        public string Munin { get; set; } = "";
        public string Guidance { get; set; } = "";
    }

    private sealed class FeedbackFile
    {
        public int Version { get; set; }
        public Feedback[] Entries { get; set; } = Array.Empty<Feedback>();
    }

    internal sealed class WritingBrief
    {
        public string Proves { get; set; } = "";
        public string Boundary { get; set; } = "";
        public string[] Feedback { get; set; } = Array.Empty<string>();
        public Exchange? Example { get; set; }
    }

    public RavenBanterBank(string directory, Action<string> warn)
    {
        feedbackPath = Path.Combine(directory, "raven-dialogue-feedback.json");
        this.warn = warn;
        try
        {
            using var stream = typeof(RavenBanterBank).Assembly.GetManifestResourceStream(EmbeddedBank)
                ?? throw new InvalidDataException("Missing embedded dialogue bank.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var bank = JsonConvert.DeserializeObject<BankFile>(reader.ReadToEnd());
            if (bank is not { Version: 1 } || bank.Categories == null) throw new InvalidDataException();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var category in bank.Categories)
            {
                if (category == null || string.IsNullOrEmpty(category.Key) ||
                    string.IsNullOrWhiteSpace(category.Proves) || string.IsNullOrWhiteSpace(category.Boundary) ||
                    category.Delivery is not ("announcement" or "card" or "check-in" or "journal") ||
                    category.Routes is not { Length: > 0 } || category.Exchanges is not { Length: >= 10 } ||
                    category.Exchanges.Any(pair => pair == null || !ValidExchange(pair.Hugin, pair.Munin) ||
                        string.IsNullOrEmpty(pair.Id) || !ids.Add(pair.Id)))
                    throw new InvalidDataException();
                foreach (string route in category.Routes)
                {
                    if (string.IsNullOrEmpty(route) || routes.ContainsKey(route)) throw new InvalidDataException();
                    routes.Add(route, category);
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
        {
            routes.Clear();
            warn("Raven authored dialogue examples could not load. The existing phrases and journal remain available.");
        }
    }

    public bool IsJournalRoute(string route) => routes.TryGetValue(route, out var category) && category.Delivery == "journal";

    public WritingBrief? Select(string route, string? relatedRoute = null)
    {
        if (!routes.TryGetValue(route, out var current)) return null;
        ReadFeedback();
        var related = relatedRoute != null && routes.TryGetValue(relatedRoute, out var previous) && previous.Delivery == "journal"
            ? previous : current;
        string exampleRoute = ReferenceEquals(related, current) ? route : relatedRoute!;
        var editorial = feedback.Where(entry => entry.Route == route || entry.Route == exampleRoute ||
            (entry.Decision is "rewrite" or "retire" &&
                ReferenceEquals(routes[entry.Route], related) && related.Exchanges.Any(pair => pair.Id == entry.ExampleId)))
            .ToArray();
        string[] guidance = editorial.Select(entry => entry.Guidance).Where(line => line.Length > 0).Distinct().Take(3).ToArray();
        var approved = editorial.Where(entry => (entry.Decision is "keep" or "rewrite") && ValidExchange(entry.Hugin, entry.Munin))
            .Select(entry => new Exchange { Id = entry.Id, Hugin = entry.Hugin, Munin = entry.Munin });
        var retired = editorial.Where(entry => (entry.Decision is "retire" or "rewrite") &&
                !string.IsNullOrWhiteSpace(entry.ExampleId))
            .Select(entry => entry.ExampleId).ToHashSet(StringComparer.Ordinal);
        var rotationKey = (route, exampleRoute);
        if (!rotations.TryGetValue(rotationKey, out var rotation) || rotation.Count == 0)
        {
            var choices = related.Exchanges.Concat(approved)
                .Where(pair => !retired.Contains(pair.Id)).OrderBy(_ => shuffle.Next()).ToArray();
            if (choices.Length > 1 && lastExamples.TryGetValue(rotationKey, out var last) && choices[0].Id == last)
                (choices[0], choices[1]) = (choices[1], choices[0]);
            rotation = new Queue<Exchange>(choices);
            rotations[rotationKey] = rotation;
        }
        var example = rotation.Count > 0 ? rotation.Dequeue() : null;
        if (example != null) lastExamples[rotationKey] = example.Id;
        return new WritingBrief
        {
            Proves = current.Proves,
            Boundary = current.Boundary,
            Feedback = guidance,
            Example = example
        };
    }

    private void ReadFeedback()
    {
        var now = DateTime.UtcNow;
        if (now < nextFeedbackRead) return;
        nextFeedbackRead = now.AddSeconds(30);
        try
        {
            var file = new FileInfo(feedbackPath);
            if (!file.Exists)
            {
                if (feedback.Length > 0)
                {
                    feedback = Array.Empty<Feedback>();
                    rotations.Clear();
                }
                feedbackStamp = null;
                warned = false;
                return;
            }
            var stamp = (file.Length, file.LastWriteTimeUtc);
            if (feedbackStamp == stamp) return;
            if (stamp.Length > FeedbackLimit) throw new InvalidDataException();
            var contents = JsonConvert.DeserializeObject<FeedbackFile>(File.ReadAllText(feedbackPath, Encoding.UTF8));
            if (contents is not { Version: 1 } || contents.Entries == null || contents.Entries.Length > 256)
                throw new InvalidDataException();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in contents.Entries)
            {
                if (entry == null || !routes.ContainsKey(entry.Route ?? "") || string.IsNullOrWhiteSpace(entry.Id) ||
                    entry.Id.Length > 80 || !entry.Id.StartsWith("feedback-", StringComparison.Ordinal) || !ids.Add(entry.Id) ||
                    entry.Decision is not ("keep" or "rewrite" or "retire"))
                    throw new InvalidDataException();
                entry.Guidance = RavenObservation.Clean(entry.Guidance, 200);
                if (entry.Decision == "retire" ? string.IsNullOrWhiteSpace(entry.ExampleId) :
                    !ValidExchange(entry.Hugin, entry.Munin))
                    throw new InvalidDataException();
            }
            feedback = contents.Entries;
            feedbackStamp = stamp;
            rotations.Clear();
            warned = false;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            if (!warned) warn("Raven dialogue feedback could not be read. Keeping the last usable feedback.");
            warned = true;
        }
    }

    private static bool ValidExchange(string? hugin, string? munin) =>
        ValidLine(hugin) && ValidLine(munin) && !string.Equals(hugin, munin, StringComparison.OrdinalIgnoreCase);

    private static bool ValidLine(string? line) =>
        !string.IsNullOrWhiteSpace(line) && line!.Length <= 180 && !line.Any(char.IsControl) &&
        line.IndexOfAny(new[] { '<', '>', '{', '}', '`' }) < 0;
}
