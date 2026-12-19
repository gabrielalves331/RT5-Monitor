using Executador.Core.Configuration;
using Xunit;

namespace Executador.Core.Tests;

public sealed class IndicatorModeControllerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly SmartSwitchOptions Defaults = new(30, 70, TimeSpan.FromSeconds(5));

    [Fact]
    public void HighUtilizationMustRemainStableForFiveSecondsBeforeSwitchingToPerformance()
    {
        var controller = new IndicatorModeController(Defaults);

        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(true, MetricKind.Temperature, 71, Start));
        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(true, MetricKind.Temperature, 95, Start.AddSeconds(4.999)));
        Assert.Equal(MetricKind.Performance,
            controller.Evaluate(true, MetricKind.Temperature, 80, Start.AddSeconds(5)));
    }

    [Fact]
    public void LowUtilizationMustRemainStableForFiveSecondsBeforeSwitchingToTemperature()
    {
        var controller = new IndicatorModeController(Defaults, MetricKind.Performance);

        Assert.Equal(MetricKind.Performance,
            controller.Evaluate(true, MetricKind.Performance, 29, Start));
        Assert.Equal(MetricKind.Performance,
            controller.Evaluate(true, MetricKind.Performance, 10, Start.AddSeconds(4)));
        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(true, MetricKind.Performance, 20, Start.AddSeconds(5)));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(70)]
    public void NeutralBandAndThresholdEdgesKeepTheCurrentMode(double utilization)
    {
        var controller = new IndicatorModeController(Defaults, MetricKind.Performance);

        Assert.Equal(MetricKind.Performance,
            controller.Evaluate(true, MetricKind.Temperature, utilization, Start));
        Assert.Equal(MetricKind.Performance,
            controller.Evaluate(true, MetricKind.Temperature, utilization, Start.AddSeconds(10)));
    }

    [Fact]
    public void LeavingTheTriggerBandResetsTheStabilityTimer()
    {
        var controller = new IndicatorModeController(Defaults);
        controller.Evaluate(true, MetricKind.Temperature, 75, Start);
        controller.Evaluate(true, MetricKind.Temperature, 75, Start.AddSeconds(4));

        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(true, MetricKind.Temperature, 50, Start.AddSeconds(4.5)));
        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(true, MetricKind.Temperature, 80, Start.AddSeconds(9.499)));
        Assert.Equal(MetricKind.Performance,
            controller.Evaluate(true, MetricKind.Temperature, 80, Start.AddSeconds(14.5)));
    }

    [Fact]
    public void DisablingAutomaticSwitchingUsesTheSelectedFixedMetricImmediately()
    {
        var controller = new IndicatorModeController(Defaults);
        controller.Evaluate(true, MetricKind.Temperature, 90, Start);

        Assert.Equal(MetricKind.Performance,
            controller.Evaluate(false, MetricKind.Performance, 10, Start.AddSeconds(1)));
        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(false, MetricKind.Temperature, 90, Start.AddSeconds(2)));
    }

    [Fact]
    public void CpuAndGpuControllersCanMakeIndependentDecisions()
    {
        var cpu = new IndicatorModeController(Defaults);
        var gpu = new IndicatorModeController(Defaults);

        cpu.Evaluate(true, MetricKind.Temperature, 85, Start);
        gpu.Evaluate(true, MetricKind.Temperature, 20, Start);
        Assert.Equal(MetricKind.Performance, cpu.Evaluate(true, MetricKind.Temperature, 85, Start.AddSeconds(5)));
        Assert.Equal(MetricKind.Temperature, gpu.Evaluate(true, MetricKind.Temperature, 20, Start.AddSeconds(5)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1d)]
    [InlineData(101d)]
    [InlineData(double.NaN)]
    public void MissingOrInvalidUtilizationDoesNotTriggerAFabricatedSwitch(double? utilization)
    {
        var controller = new IndicatorModeController(Defaults);

        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(true, MetricKind.Temperature, utilization, Start));
        Assert.Equal(MetricKind.Temperature,
            controller.Evaluate(true, MetricKind.Temperature, 90, Start.AddSeconds(5)));
    }
}
