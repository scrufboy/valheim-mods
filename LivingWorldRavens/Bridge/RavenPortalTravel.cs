using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LwcRavens;

internal sealed class RavenPortalTravel
{
    internal sealed class Portal
    {
        public Portal(ZDOID id, ZDOID partner, Vector3 position, string tag) =>
            (Id, Partner, Position, Tag) = (id, partner, position, tag);
        public ZDOID Id { get; }
        public ZDOID Partner { get; }
        public Vector3 Position { get; }
        public string Tag { get; }
    }

    internal readonly struct Journey
    {
        public Journey(Vector3 departure, string? tag) => (Departure, Tag) = (departure, tag);
        public Vector3 Departure { get; }
        public string? Tag { get; }
    }

    private const float PortalRadiusSquared = 7f * 7f;
    private const float MinimumJumpSquared = 35f * 35f;
    private const float MaximumSampleGap = 7f;
    private const float DepartureLifetime = 15f;
    private const float ArrivalLifetime = 5f;
    private readonly Dictionary<ZDOID, Sample> present = new();

    private sealed class Sample
    {
        public long Peer;
        public float At;
        public Vector3 Position;
        public float DepartureAt;
        public Vector3 Departure;
        public Portal[] Origins = System.Array.Empty<Portal>();
        public float ArrivalUntil;
    }

    internal static bool MatchesPeer(long peer, ZDOID character, long owner) =>
        peer != 0 && !character.IsNone() && character.UserID == peer && owner == peer;

    public Journey? Observe(long peer, ZDOID character, float now, Vector3 position, IReadOnlyList<Portal> portals)
    {
        var nearby = portals.Where(portal => (position - portal.Position).sqrMagnitude <= PortalRadiusSquared).ToArray();
        if (!present.TryGetValue(character, out var sample) || sample.Peer != peer ||
            now <= sample.At || now - sample.At > MaximumSampleGap)
        {
            sample = new Sample { Peer = peer };
            present[character] = sample;
        }
        else if (sample.Origins.Length > 0 && now - sample.DepartureAt <= DepartureLifetime &&
            (position - sample.Position).sqrMagnitude >= MinimumJumpSquared)
        {
            sample.ArrivalUntil = now + ArrivalLifetime;
        }
        sample.At = now;
        sample.Position = position;

        if (sample.ArrivalUntil > now)
        {
            var candidates = (from origin in sample.Origins
                              from arrival in nearby
                              where origin.Id != arrival.Id && origin.Partner == arrival.Id && arrival.Partner == origin.Id
                              select (origin, arrival)).Take(2).ToArray();
            if (candidates.Length != 1) return null;

            var (from, to) = candidates[0];
            string? tag = from.Tag == to.Tag && !string.IsNullOrWhiteSpace(to.Tag) ? to.Tag : null;
            var journey = new Journey(sample.Departure, tag);
            Arm(sample, now, position, nearby);
            return journey;
        }

        if (nearby.Length > 0) Arm(sample, now, position, nearby);
        return null;
    }

    private static void Arm(Sample sample, float now, Vector3 position, Portal[] nearby)
    {
        sample.DepartureAt = now;
        sample.Departure = position;
        sample.Origins = nearby;
        sample.ArrivalUntil = 0;
    }

    internal static string Describe(string player, string from, string to, string? tag)
    {
        string label = tag == null ? "a portal" : $"the **{Voice.Escape(tag, 80)}** portal";
        return $"🌀 **{Voice.Escape(player, 60)}** appears to have taken {label} · **{from} → {to}**.";
    }

    public void RetainOnline(ISet<ZDOID> characters)
    {
        foreach (var id in present.Keys.Where(id => !characters.Contains(id)).ToArray())
            present.Remove(id);
    }

}
