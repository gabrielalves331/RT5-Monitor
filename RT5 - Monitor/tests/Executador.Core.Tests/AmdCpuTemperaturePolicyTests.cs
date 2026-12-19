using Executador.Core.Monitoring;
using Xunit;

namespace Executador.Core.Tests;

public sealed class AmdCpuTemperaturePolicyTests
{
    [Fact]
    public void ZeroTctlTdieReadingIsUnavailableInsteadOfDisplayedAsZero()
    {
        var selected = AmdCpuTemperaturePolicy.SelectTemperature(
        [
            new CpuTemperatureSensorReading("Core (Tctl/Tdie)", "Temperature", 0)
        ]);

        Assert.Null(selected);
    }

    [Fact]
    public void ValidTctlTdieReadingIsSelected()
    {
        var selected = AmdCpuTemperaturePolicy.SelectTemperature(
        [
            new CpuTemperatureSensorReading("Core (Tctl/Tdie)", "Temperature", 47.3)
        ]);

        Assert.Equal(47.3, selected);
    }

    [Fact]
    public void ValidPackageReadingCanBeUsedWhenPreferredTctlTdieIsZero()
    {
        var selected = AmdCpuTemperaturePolicy.SelectTemperature(
        [
            new CpuTemperatureSensorReading("Core (Tctl/Tdie)", "Temperature", 0),
            new CpuTemperatureSensorReading("CPU Package", "Temperature", 46.8)
        ]);

        Assert.Equal(46.8, selected);
    }

    [Fact]
    public void NonTemperatureSensorIsNotSelectedEvenIfItsNameAndValueMatch()
    {
        var selected = AmdCpuTemperaturePolicy.SelectTemperature(
        [
            new CpuTemperatureSensorReading("CPU Package", "Power", 35)
        ]);

        Assert.Null(selected);
    }

    [Fact]
    public void NullNonFiniteOrUnrecognizedTemperatureIsUnavailable()
    {
        var selected = AmdCpuTemperaturePolicy.SelectTemperature(
        [
            new CpuTemperatureSensorReading("Core (Tctl/Tdie)", "Temperature", null),
            new CpuTemperatureSensorReading("Core (Tctl/Tdie)", "Temperature", double.NaN),
            new CpuTemperatureSensorReading("Ambient", "Temperature", 42)
        ]);

        Assert.Null(selected);
    }

    [Fact]
    public void KnownAMDTemperatureNamesAreAcceptedWithoutCaseSensitivity()
    {
        var selected = AmdCpuTemperaturePolicy.SelectTemperature(
        [
            new CpuTemperatureSensorReading("CPU Die", "Temperature", 48.1)
        ]);

        Assert.Equal(48.1, selected);
    }
}
