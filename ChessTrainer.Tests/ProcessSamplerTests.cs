using ChessTrainer.Core.Analysis;

namespace ChessTrainer.Tests;

public class ProcessSamplerTests
{
    [Fact]
    public void Samples_are_throttled_normalized_and_reset_on_process_change_or_loss()
    {
        var clock = new ManualTimeProvider();
        int reads = 0;
        double cpuSeconds = 3;
        bool available = true;
        var sampler = new ProcessSampler(clock, _ =>
        {
            reads++;
            return available ? (TimeSpan.FromSeconds(cpuSeconds), 5 * 1024 * 1024) : null;
        });

        var first = sampler.Sample(11)!;
        Assert.Null(first.CpuPercent);
        Assert.Equal(5, first.WorkingSetMiB);
        clock.Advance(499);
        Assert.Same(first, sampler.Sample(11));
        Assert.Equal(1, reads);

        clock.Advance(1);
        cpuSeconds += 0.125 * Environment.ProcessorCount;
        Assert.Equal(25, sampler.Sample(11)!.CpuPercent);
        Assert.Null(sampler.Sample(22)!.CpuPercent);
        available = false;
        clock.Advance(500);
        Assert.Null(sampler.Sample(22));
        available = true;
        clock.Advance(500);
        Assert.Null(sampler.Sample(22)!.CpuPercent);
        Assert.Null(sampler.Sample(null));
        Assert.Equal(5, reads);
    }
}
