using Vortice.DXGI;

namespace FramePlayer.Engine;

/// The graphics card the app decodes and draws on, as Windows describes it. All sizes in bytes.
/// DedicatedBytes: memory on the card itself (next to nothing on integrated graphics).
/// SharedBytes: the PC's ordinary memory Windows lends to graphics, usually half of what the PC has.
/// BudgetBytes / UsageBytes: how much of the memory frames live in (the card's own, or the loan on integrated
/// graphics) Windows lets this program have right now, and how much it is using. Other programs lower the budget.
/// The usage is Windows' own bookkeeping and no measure of the buffer: a buffered frame counts twice in it (once
/// for each of the app's two graphics devices), and frames Windows has moved off a crowded card do not count at all.
/// SharedBudgetBytes / SharedUsageBytes: the same for the loan on a card with its own memory, where anything that
/// ends up there is slow. All four are 0 when Windows does not say (MemoryKnown false).
/// SoftwareAdapter: there is no real graphics card; Windows draws with the processor.
public sealed record GpuFacts(string Name, long DedicatedBytes, long SharedBytes, long BudgetBytes, long UsageBytes,
    long SharedBudgetBytes, long SharedUsageBytes, bool MemoryKnown, bool SoftwareAdapter)
{
    /// What is left of the budget; negative when the program is over it.
    public long HeadroomBytes => BudgetBytes - UsageBytes;
}

sealed partial class Gpu
{
    /// Test only: answer as if the card had this much memory of its own and on loan.
    internal (long Dedicated, long Shared)? Pretend;

    /// Asks Windows afresh. Any thread.
    public GpuFacts Facts()
    {
        AdapterDescription1 d = _adapter.Description1;
        var (dedicated, shared) = Pretend ?? ((long)(ulong)d.DedicatedVideoMemory, (long)(ulong)d.SharedSystemMemory);
        bool software = d.Flags.HasFlag(AdapterFlags.Software);
        try
        {
            QueryVideoMemoryInfo own = _adapter.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
            QueryVideoMemoryInfo lent = _adapter.QueryVideoMemoryInfo(0, MemorySegmentGroup.NonLocal);
            return new GpuFacts(AdapterName, dedicated, shared, (long)own.Budget, (long)own.CurrentUsage,
                (long)lent.Budget, (long)lent.CurrentUsage, own.Budget > 0, software);
        }
        catch (SharpGen.Runtime.SharpGenException) // some adapters (remote sessions, basic drivers) do not keep these figures
        {
            return new GpuFacts(AdapterName, dedicated, shared, 0, 0, 0, 0, false, software);
        }
    }
}
