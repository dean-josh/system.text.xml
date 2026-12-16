using System.Threading;

namespace XmlNext.Text.Xml;

/// <summary>
/// Diagnostic counters for streaming deserialization (passes, scans for incomplete elements, buffer moves of sequence
/// readers). Off unless a test turns them on; used to explain benchmark differences.
/// </summary>
internal static class XmlStreamingCounters
{
    public static bool Enabled;

    /// <summary>
    /// Whether collections read their complete items in optimistic runs (no scan for incomplete elements; measured faster on
    /// 2026-10-15, see docs/DESIGN.md). False uses the scanned runs; the diagnostics compare the two.
    /// </summary>
    public static bool UseOptimisticRuns = true;

    public static long Passes;
    public static long PassBytes;
    public static long Scans;
    public static long ScanBytes;
    public static long ScansAfterNull;
    public static long ScansBeforeStart;
    public static long LimitQueries;
    public static long Repositions;
    public static long Joins;
    public static long JoinedBytes;
    public static long MaxOpen;
    public static long RawReads;
    public static long RawBytes;
    public static long Compactions;
    public static long CompactedBytes;
    public static long Grows;
    public static long GrownBytes;
    public static long Runs;
    public static long OptimisticRuns;
    public static long Rollbacks;
    public static long RollbackExceptions;

    public static void Reset()
    {
        Passes = PassBytes = Scans = ScanBytes = ScansAfterNull = ScansBeforeStart = LimitQueries = 0;
        Repositions = Joins = JoinedBytes = MaxOpen = 0;
        RawReads = RawBytes = Compactions = CompactedBytes = Grows = GrownBytes = Runs = 0;
        OptimisticRuns = Rollbacks = RollbackExceptions = 0;
    }

    public static string Report() =>
        $"passes={Passes} passBytes={PassBytes} limitQueries={LimitQueries} scans={Scans} (afterNull={ScansAfterNull}, beforeStart={ScansBeforeStart}) " +
        $"scanBytes={ScanBytes} maxOpen={MaxOpen} repositions={Repositions} joins={Joins} joinedBytes={JoinedBytes} " +
        $"rawReads={RawReads} rawBytes={RawBytes} compactions={Compactions} compactedBytes={CompactedBytes} grows={Grows} grownBytes={GrownBytes} runs={Runs} optimisticRuns={OptimisticRuns} rollbacks={Rollbacks} (exceptions={RollbackExceptions})";

    public static void Add(ref long counter, long value)
    {
        if (Enabled)
        {
            Interlocked.Add(ref counter, value);
        }
    }
}
