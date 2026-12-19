using Executador.Core.Configuration;
using Executador.Display;
using Xunit;

namespace Executador.Core.Tests;

public sealed class Rt5PacketEncoderTests
{
    [Fact]
    public void EncodeSegments_MatchesOriginalBinary_TempC_65_52()
    {
        byte[] expected =
        [
            0xB6, 0x05, 0x86, 0x01, 0xB4, 0x03, 0x76, 0x03,
            0x72, 0x01, 0x62, 0x05, 0x56, 0x00, 0x00, 0x00
        ];

        var actual = Rt5PacketEncoder.EncodeSegments(
            cpuValue: 65,
            cpuMode: Rt5DisplayMode.TemperatureCelsius,
            gpuValue: 52,
            gpuMode: Rt5DisplayMode.TemperatureCelsius);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EncodeSegments_MatchesOriginalBinary_Utilization_100_88()
    {
        byte[] expected =
        [
            0xF6, 0x07, 0xF7, 0x05, 0xF6, 0x05, 0x72, 0x05,
            0xF4, 0x05, 0xF6, 0x07, 0xF7, 0x00, 0x00, 0x00
        ];

        var actual = Rt5PacketEncoder.EncodeSegments(
            cpuValue: 100,
            cpuMode: Rt5DisplayMode.UtilizationPercent,
            gpuValue: 88,
            gpuMode: Rt5DisplayMode.UtilizationPercent);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EncodeSegments_MatchesOriginalBinary_TempC_0_0()
    {
        byte[] expected =
        [
            0x24, 0x04, 0x24, 0x00, 0x24, 0x02, 0x00, 0x02,
            0x24, 0x00, 0x24, 0x04, 0x24, 0x00, 0x00, 0x00
        ];

        var actual = Rt5PacketEncoder.EncodeSegments(
            cpuValue: 0,
            cpuMode: Rt5DisplayMode.TemperatureCelsius,
            gpuValue: 0,
            gpuMode: Rt5DisplayMode.TemperatureCelsius);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EncodeSegments_MatchesOriginalBinary_TempC_105_9()
    {
        byte[] expected =
        [
            0x46, 0x05, 0x67, 0x01, 0x66, 0x03, 0x66, 0x02,
            0x60, 0x01, 0x62, 0x04, 0x67, 0x00, 0x00, 0x00
        ];

        var actual = Rt5PacketEncoder.EncodeSegments(
            cpuValue: 105,
            cpuMode: Rt5DisplayMode.TemperatureCelsius,
            gpuValue: 9,
            gpuMode: Rt5DisplayMode.TemperatureCelsius);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EncodeSegments_MatchesOriginalBinary_TempF_149_125_WithCelsiusBars()
    {
        byte[] expected =
        [
            0x8C, 0x05, 0xB7, 0x03, 0xB6, 0x01, 0x7C, 0x01,
            0x72, 0x03, 0x56, 0x05, 0x65, 0x00, 0x00, 0x00
        ];

        // No aplicativo original, as barras no modo °F continuam calculadas a partir de CPUTempC / GPUTempC.
        var actual = Rt5PacketEncoder.EncodeSegments(
            cpuValue: 149,
            cpuMode: Rt5DisplayMode.TemperatureFahrenheit,
            gpuValue: 125,
            gpuMode: Rt5DisplayMode.TemperatureFahrenheit,
            cpuBarValue: 65,
            gpuBarValue: 52);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EncodeFrame_WritesHeaderLegacyBlockAndSegmentsTo64BytePayload()
    {
        var frame = new DisplayFrame(
            DateTimeOffset.UtcNow,
            new DisplayIndicator(MetricKind.Temperature, 65.2),
            new DisplayIndicator(MetricKind.Temperature, 51.8));

        var payload = Rt5PacketEncoder.EncodeFrame(frame, sequenceNumber: 0x2A);

        Assert.Equal(Rt5PacketEncoder.PayloadLength, payload.Length);
        Assert.Equal(0x2A, payload[0]);
        Assert.Equal(0x00, payload[1]);
        Assert.Equal(0x02, payload[2]);
        Assert.Equal(Rt5PacketEncoder.LegacyBlock1Default.ToArray(), payload[24..40]);

        byte[] expectedSegments =
        [
            0xB6, 0x05, 0x86, 0x01, 0xB4, 0x03, 0x76, 0x03,
            0x72, 0x01, 0x62, 0x05, 0x56, 0x00, 0x00, 0x00
        ];
        Assert.Equal(expectedSegments, payload[40..56]);
        Assert.All(payload[56..64], b => Assert.Equal(0x00, b));
    }

    [Fact]
    public void EncodeFrame_SupportsIndependentCpuAndGpuModesWithoutBitCollision()
    {
        var cpuOnlyTemp = Rt5PacketEncoder.EncodeSegments(65, Rt5DisplayMode.TemperatureCelsius, null, Rt5DisplayMode.UtilizationPercent);
        var gpuOnlyUtil = Rt5PacketEncoder.EncodeSegments(null, Rt5DisplayMode.TemperatureCelsius, 88, Rt5DisplayMode.UtilizationPercent);

        var mixedFrame = new DisplayFrame(
            DateTimeOffset.UtcNow,
            new DisplayIndicator(MetricKind.Temperature, 65),
            new DisplayIndicator(MetricKind.Performance, 88));

        var mixedPayload = Rt5PacketEncoder.EncodeFrame(mixedFrame, sequenceNumber: 1);
        var mixedSegments = mixedPayload[40..56];

        // CPU side (°C) em bytes ímpares 1,3,5 e bits 0..2,6 dos pares; GPU side (%) em 7,9,11 e bits 3..5,7 dos pares.
        var fullTemp = Rt5PacketEncoder.EncodeSegments(65, Rt5DisplayMode.TemperatureCelsius, 52, Rt5DisplayMode.TemperatureCelsius);
        var fullUtil = Rt5PacketEncoder.EncodeSegments(100, Rt5DisplayMode.UtilizationPercent, 88, Rt5DisplayMode.UtilizationPercent);

        // Os bytes ímpares de CPU (1, 3, 5) devem bater exatamente com fullTemp.
        Assert.Equal(fullTemp[1], mixedSegments[1]);
        Assert.Equal(fullTemp[3], mixedSegments[3]);
        Assert.Equal(fullTemp[5], mixedSegments[5]);

        // Os bytes ímpares de GPU (7, 9, 11) devem bater exatamente com fullUtil.
        Assert.Equal(fullUtil[7], mixedSegments[7]);
        Assert.Equal(fullUtil[9], mixedSegments[9]);
        Assert.Equal(fullUtil[11], mixedSegments[11]);

        // Nos bytes pares, a máscara de CPU (0x47) bate com fullTemp e a de GPU (0xB8) bate com fullUtil.
        for (var i = 0; i <= 12; i += 2)
        {
            Assert.Equal(fullTemp[i] & 0x47, mixedSegments[i] & 0x47);
            Assert.Equal(fullUtil[i] & 0xB8, mixedSegments[i] & 0xB8);
        }

        // Garante que valores nulos produzem traços ('--') e não zero.
        Assert.NotEqual(0, cpuOnlyTemp[6] & 0x30); // GPU '--' acende segmento g em índice 6 (bits 0x10 e 0x20)
        Assert.NotEqual(0, gpuOnlyUtil[8] & 0x02); // CPU tens '-' em índice 8 (bit 0x02)
        Assert.NotEqual(0, gpuOnlyUtil[6] & 0x04); // CPU ones '-' em índice 6 (bit 0x04)
    }

    [Fact]
    public void EncodeFrame_MissingValuesRenderDashesWithoutBars()
    {
        var frame = new DisplayFrame(
            DateTimeOffset.UtcNow,
            new DisplayIndicator(MetricKind.Temperature, null),
            new DisplayIndicator(MetricKind.Performance, double.NaN));

        var payload = Rt5PacketEncoder.EncodeFrame(frame, sequenceNumber: 0);
        var segments = payload[40..56];

        // Nenhum bit de barra de nível deve acender (0x40/0x80 nos pares e 0x01 nos ímpares).
        for (var i = 0; i <= 12; i += 2)
            Assert.Equal(0, segments[i] & 0xC0);
        Assert.Equal(0, segments[1] & 0x01);
        Assert.Equal(0, segments[3] & 0x01);
        Assert.Equal(0, segments[5] & 0x01);
        Assert.Equal(0, segments[7] & 0x01);
        Assert.Equal(0, segments[9] & 0x01);
        Assert.Equal(0, segments[11] & 0x01);

        // Segmentos 'g' acesos para "--" em CPU e GPU.
        Assert.Equal(0x02, segments[8] & 0x02);
        Assert.Equal(0x04, segments[6] & 0x04);
        Assert.Equal(0x30, segments[6] & 0x30);
    }

    [Fact]
    public void EncodeShutdown_ProducesExactOriginalClosingPacket()
    {
        var packet = Rt5PacketEncoder.EncodeShutdown();

        Assert.Equal(Rt5PacketEncoder.PayloadLength, packet.Length);
        Assert.Equal(0x00, packet[0]);
        Assert.Equal(0x0F, packet[1]);
        for (var i = 2; i < packet.Length; i++)
            Assert.Equal(0x00, packet[i]);
    }
}
