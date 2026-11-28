using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace LwcRavens;

internal sealed class RavenDialogueAudit
{
    private const long RotationBytes = 2 * 1024 * 1024;
    private const int Archives = 4;
    private const int QueueLimit = 256;
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly Queue<string> pending = new();
    private readonly string path;
    private readonly string session;
    private readonly Action<string> warn;
    private bool warned;

    public RavenDialogueAudit(string directory, string session, Action<string> warn)
    {
        path = Path.Combine(directory, "dialogue-review.jsonl");
        this.session = session;
        this.warn = warn;
    }

    public void Record(string route, string outcome, string detail, string? dialogue)
    {
        var line = JsonConvert.SerializeObject(new
        {
            at = DateTimeOffset.UtcNow,
            session,
            route,
            outcome,
            detail,
            dialogue = dialogue == null ? null : RavenObservation.Clean(dialogue, 500)
        });
        lock (pending)
        {
            if (pending.Count == QueueLimit) pending.Dequeue();
            pending.Enqueue(line);
        }
    }

    public void Flush()
    {
        string[] batch;
        lock (pending)
        {
            if (pending.Count == 0) return;
            batch = pending.ToArray();
            pending.Clear();
        }
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length >= RotationBytes)
            {
                File.Delete(path + "." + Archives);
                for (int index = Archives - 1; index >= 1; index--)
                    if (File.Exists(path + "." + index)) File.Move(path + "." + index, path + "." + (index + 1));
                File.Move(path, path + ".1");
            }
            File.AppendAllLines(path, batch, Utf8);
            warned = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!warned) warn("Ravens dialogue review log could not be written: " + error.GetType().Name);
            warned = true;
            lock (pending)
            {
                var recent = pending.ToArray();
                pending.Clear();
                foreach (string line in batch)
                    if (pending.Count + recent.Length < QueueLimit) pending.Enqueue(line);
                foreach (string line in recent) pending.Enqueue(line);
            }
        }
    }
}
