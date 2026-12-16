using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>
/// Remembers the UsernameToken nonces seen while their tokens are valid, so <see cref="WsSecurityHeader.Validate"/> can
/// reject a token sent again (replay detection, as WCF's <c>DetectReplays</c>). Set one on
/// <see cref="WsSecurityValidationOptions.NonceCache"/>; implement it over a shared store for several servers.
/// </summary>
public interface IWsNonceCache
{
    /// <summary>
    /// Records <paramref name="key"/> (the user name and the nonce) until <paramref name="expiresUtc"/>; false when it was
    /// already recorded and has not expired (a replay), or cannot be recorded (the message is then refused).
    /// </summary>
    bool TryAdd(string key, DateTime nowUtc, DateTime expiresUtc);
}

/// <summary>
/// An in-memory <see cref="IWsNonceCache"/> for one process: thread-safe, its entries removed once expired, at most
/// <see cref="MaxEntries"/> at a time (beyond, new tokens are refused rather than forgotten: an attacker cannot push a
/// nonce out to replay it).
/// </summary>
public sealed class WsNonceCache : IWsNonceCache
{
    private readonly ConcurrentDictionary<string, DateTime> _entries = new(StringComparer.Ordinal);
    private long _nextPurgeTicks;
    private int _purging;
    private int _count;

    /// <summary>Gets or sets the most entries kept (default 100,000).</summary>
    public int MaxEntries { get; set; } = 100_000;

    /// <summary>Gets the number of entries (expired ones may still be counted until the next purge).</summary>
    public int Count => Volatile.Read(ref _count);

    /// <inheritdoc/>
    public bool TryAdd(string key, DateTime nowUtc, DateTime expiresUtc)
    {
        ArgumentNullException.ThrowIfNull(key);
        Purge(nowUtc);
        while (true)
        {
            if (_entries.TryGetValue(key, out DateTime known))
            {
                if (known >= nowUtc)
                {
                    return false; // seen, and still within its lifetime
                }

                if (_entries.TryUpdate(key, expiresUtc, known))
                {
                    return true; // seen long ago (expired, not purged yet)
                }

                continue; // changed meanwhile: look again
            }

            if (Interlocked.Increment(ref _count) > MaxEntries)
            {
                Interlocked.Decrement(ref _count);
                return false; // full of live entries: refuse rather than forget one
            }

            if (_entries.TryAdd(key, expiresUtc))
            {
                return true;
            }

            Interlocked.Decrement(ref _count); // added by another request meanwhile: look again
        }
    }

    /// <summary>Removes the expired entries, at most once a second (a full cache does not make every request scan it).</summary>
    private void Purge(DateTime nowUtc)
    {
        long now = nowUtc.Ticks;
        if (now < Interlocked.Read(ref _nextPurgeTicks) || Interlocked.Exchange(ref _purging, 1) == 1)
        {
            return;
        }

        try
        {
            foreach (var entry in _entries)
            {
                if (entry.Value < nowUtc && ((ICollection<KeyValuePair<string, DateTime>>)_entries).Remove(entry))
                {
                    Interlocked.Decrement(ref _count);
                }
            }

            Interlocked.Exchange(ref _nextPurgeTicks, now + TimeSpan.TicksPerSecond);
        }
        finally
        {
            Interlocked.Exchange(ref _purging, 0);
        }
    }
}
