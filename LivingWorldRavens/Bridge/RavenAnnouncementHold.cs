using System;
using System.Collections.Generic;
using System.Linq;

namespace LwcRavens;

internal sealed class RavenAnnouncementHold
{
    // Vanilla clients have a four-second fade and accept no duration in the HUD RPC.
    internal const int DefaultSeconds = 14;
    internal const int MinimumSeconds = 6;
    internal const int MaximumSeconds = 24;
    private const float RefreshInterval = 2f;
    private const float NativeFadeSeconds = 4f;
    private readonly Dictionary<long, Pending> pending = new();

    internal void Replace(IEnumerable<long> recipients, string? message, float now, int seconds)
    {
        float lastRefresh = now + Math.Max(MinimumSeconds, Math.Min(MaximumSeconds, seconds)) - NativeFadeSeconds;
        foreach (long recipient in recipients)
        {
            if (message == null)
                pending.Remove(recipient);
            else
                pending[recipient] = new Pending(message, Math.Min(now + RefreshInterval, lastRefresh), lastRefresh);
        }
    }

    internal void Refresh(float now, Func<long, bool> isConnected, Action<long, string> send)
    {
        if (pending.Count == 0)
            return;

        foreach (var entry in pending.ToArray())
        {
            long recipient = entry.Key;
            Pending message = entry.Value;
            if (!isConnected(recipient) || now >= message.NextRefresh + RefreshInterval)
            {
                pending.Remove(recipient);
                continue;
            }

            if (now < message.NextRefresh)
                continue;

            send(recipient, message.Text);
            if (message.NextRefresh >= message.LastRefresh)
                pending.Remove(recipient);
            else
                pending[recipient] = new Pending(message.Text,
                    Math.Min(message.NextRefresh + RefreshInterval, message.LastRefresh), message.LastRefresh);
        }
    }

    private sealed class Pending
    {
        internal readonly string Text;
        internal readonly float NextRefresh;
        internal readonly float LastRefresh;

        internal Pending(string text, float nextRefresh, float lastRefresh)
        {
            Text = text;
            NextRefresh = nextRefresh;
            LastRefresh = lastRefresh;
        }
    }
}
