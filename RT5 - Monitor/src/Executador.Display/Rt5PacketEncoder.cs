using Executador.Core.Configuration;

namespace Executador.Display;

public enum Rt5DisplayMode
{
    TemperatureCelsius = 0,
    TemperatureFahrenheit = 1,
    UtilizationPercent = 2
}

/// <summary>
/// Codificador do protocolo USB HID / TM1721 do visor externo 1st Player RT5.
/// Baseado na engenharia reversa do aplicativo oficial (1ST PC Monitoring.exe):
/// - Dispositivo USB HID VID 0x5131 / PID 0x2007
/// - Payload de 64 bytes com contador sequencial em [0], tipo 0x02 em [2],
///   bloco legado TM1721_show1 em [24..39] e mapa de segmentos TM1721_show4 (CPU/GPU) em [40..55].
/// - Os bits de CPU (esquerda) e GPU (direita) são disjuntos, permitindo modos independentes.
/// </summary>
public static class Rt5PacketEncoder
{
    public const ushort VendorId = 0x5131;
    public const ushort ProductId = 0x2007;
    public const int PayloadLength = 64;
    public const int SegmentBufferLength = 16;
    public const int LegacyBlockOffset = 24;
    public const int DisplayBlockOffset = 40;
    public const byte PacketTypeDisplay = 0x02;
    public const byte ShutdownCommandByte = 0x0F;

    /// <summary>
    /// Bytes constantes produzidos por TM1721_show1 no aplicativo original quando ValueArray está zerado.
    /// Mantidos em payload[24..39] para paridade bit-a-bit com o pacote original.
    /// </summary>
    public static ReadOnlySpan<byte> LegacyBlock1Default =>
    [
        0xFD, 0x08, 0x08, 0x08, 0xFD, 0x08, 0xDD, 0x0F,
        0xD0, 0xDF, 0x8F, 0x00, 0x00, 0x00, 0x00, 0x00
    ];

    // Máscaras de 7 segmentos na ordem padrão: bit 0=a, 1=b, 2=c, 3=d, 4=e, 5=f, 6=g.
    private static readonly byte[] SevenSegmentDigitMasks =
    [
        0b011_1111, // 0: a,b,c,d,e,f
        0b000_0110, // 1: b,c
        0b101_1011, // 2: a,b,d,e,g
        0b100_1111, // 3: a,b,c,d,g
        0b110_0110, // 4: b,c,f,g
        0b110_1101, // 5: a,c,d,f,g
        0b111_1101, // 6: a,c,d,e,f,g
        0b000_0111, // 7: a,b,c
        0b111_1111, // 8: a,b,c,d,e,f,g
        0b110_1111  // 9: a,b,c,d,f,g
    ];

    private const byte DashMask = 0b100_0000; // Apenas segmento g ('-')

    // Mapeamento (a, b, c, d, e, f, g) -> índice em lcd_buf para cada dígito do TM1721_show4.
    private static readonly int[] CpuHundredsIndices = [0, 2, 12, 10, 8, 4, 6];   // bit 0x01 (smgl3)
    private static readonly int[] CpuTensIndices     = [12, 4, 2, 6, 0, 10, 8];   // bit 0x02 (smgl2)
    private static readonly int[] CpuOnesIndices     = [2, 10, 4, 12, 8, 0, 6];   // bit 0x04 (smgl1)

    private static readonly int[] GpuHundredsIndices = [10, 0, 6, 8, 4, 12, 2];   // bit 0x08 (smgr3)
    private static readonly int[] GpuTensIndices     = [4, 2, 12, 8, 10, 0, 6];   // bit 0x10 (smgr2)
    private static readonly int[] GpuOnesIndices     = [8, 10, 2, 4, 0, 12, 6];   // bit 0x20 (smgr1)

    // 10 segmentos de barra de nível para CPU e GPU (em ordem crescente de 1 a 10).
    private static readonly (int Index, byte Bit)[] CpuBarSegments =
    [
        (6, 0x40), (8, 0x40), (10, 0x40), (12, 0x40), (1, 0x01),
        (5, 0x01), (3, 0x01), (2, 0x40), (4, 0x40), (0, 0x40)
    ];

    private static readonly (int Index, byte Bit)[] GpuBarSegments =
    [
        (9, 0x01), (11, 0x01), (0, 0x80), (2, 0x80), (4, 0x80),
        (7, 0x01), (12, 0x80), (10, 0x80), (8, 0x80), (6, 0x80)
    ];

    public static byte[] EncodeFrame(DisplayFrame frame, byte sequenceNumber)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var cpuMode = ToDisplayMode(frame.Cpu.Metric);
        var gpuMode = ToDisplayMode(frame.Gpu.Metric);
        var cpuValue = NormalizeDisplayValue(frame.Cpu.Value);
        var gpuValue = NormalizeDisplayValue(frame.Gpu.Value);

        return EncodeTelemetry(cpuValue, cpuMode, gpuValue, gpuMode, sequenceNumber);
    }

    public static byte[] EncodeTelemetry(
        int? cpuValue,
        Rt5DisplayMode cpuMode,
        int? gpuValue,
        Rt5DisplayMode gpuMode,
        byte sequenceNumber,
        int? cpuBarValue = null,
        int? gpuBarValue = null)
    {
        var payload = new byte[PayloadLength];
        payload[0] = sequenceNumber;
        payload[2] = PacketTypeDisplay;

        LegacyBlock1Default.CopyTo(payload.AsSpan(LegacyBlockOffset, SegmentBufferLength));

        var segments = EncodeSegments(cpuValue, cpuMode, gpuValue, gpuMode, cpuBarValue, gpuBarValue);
        segments.CopyTo(payload, DisplayBlockOffset);

        return payload;
    }

    public static byte[] EncodeSegments(
        int? cpuValue,
        Rt5DisplayMode cpuMode,
        int? gpuValue,
        Rt5DisplayMode gpuMode,
        int? cpuBarValue = null,
        int? gpuBarValue = null)
    {
        var lcdBuf = new byte[SegmentBufferLength];

        EncodeCpuSide(lcdBuf, cpuValue, cpuMode, cpuBarValue ?? cpuValue);
        EncodeGpuSide(lcdBuf, gpuValue, gpuMode, gpuBarValue ?? gpuValue);

        return lcdBuf;
    }

    /// <summary>
    /// Pacote enviado no encerramento do aplicativo oficial (frmMain_FormClosing)
    /// para limpar/desligar o visor externo.
    /// </summary>
    public static byte[] EncodeShutdown()
    {
        var payload = new byte[PayloadLength];
        payload[1] = ShutdownCommandByte;
        return payload;
    }

    private static Rt5DisplayMode ToDisplayMode(MetricKind kind) => kind switch
    {
        MetricKind.Temperature => Rt5DisplayMode.TemperatureCelsius,
        MetricKind.Performance => Rt5DisplayMode.UtilizationPercent,
        _ => Rt5DisplayMode.TemperatureCelsius
    };

    private static int? NormalizeDisplayValue(double? raw)
    {
        if (raw is not double value || !double.IsFinite(value))
            return null;

        var rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, 0, 999);
    }

    private static void EncodeCpuSide(byte[] lcdBuf, int? value, Rt5DisplayMode mode, int? barSourceValue)
    {
        // Ícone CPU + unidade/modo
        switch (mode)
        {
            case Rt5DisplayMode.TemperatureCelsius:
                OrBit(lcdBuf, 1, 0x04);
                OrBit(lcdBuf, 5, 0x02);
                break;
            case Rt5DisplayMode.TemperatureFahrenheit:
                OrBit(lcdBuf, 1, 0x04);
                OrBit(lcdBuf, 3, 0x02);
                break;
            case Rt5DisplayMode.UtilizationPercent:
                OrBit(lcdBuf, 1, 0x04);
                OrBit(lcdBuf, 5, 0x04);
                OrBit(lcdBuf, 3, 0x04);
                OrBit(lcdBuf, 1, 0x02);
                break;
        }

        if (value is int number)
        {
            var clamped = Math.Clamp(number, 0, 999);
            if (clamped >= 100)
                WriteDigitMask(lcdBuf, CpuHundredsIndices, 0x01, SevenSegmentDigitMasks[(clamped / 100) % 10]);
            if (clamped >= 10)
                WriteDigitMask(lcdBuf, CpuTensIndices, 0x02, SevenSegmentDigitMasks[(clamped / 10) % 10]);
            WriteDigitMask(lcdBuf, CpuOnesIndices, 0x04, SevenSegmentDigitMasks[clamped % 10]);
        }
        else
        {
            // Sensor indisponível: exibe "--" sem simular zero.
            WriteDigitMask(lcdBuf, CpuTensIndices, 0x02, DashMask);
            WriteDigitMask(lcdBuf, CpuOnesIndices, 0x04, DashMask);
        }

        WriteBarGraph(lcdBuf, CpuBarSegments, barSourceValue);
    }

    private static void EncodeGpuSide(byte[] lcdBuf, int? value, Rt5DisplayMode mode, int? barSourceValue)
    {
        // Ícone GPU + unidade/modo
        switch (mode)
        {
            case Rt5DisplayMode.TemperatureCelsius:
                OrBit(lcdBuf, 11, 0x04);
                OrBit(lcdBuf, 7, 0x02);
                break;
            case Rt5DisplayMode.TemperatureFahrenheit:
                OrBit(lcdBuf, 11, 0x04);
                OrBit(lcdBuf, 9, 0x02);
                break;
            case Rt5DisplayMode.UtilizationPercent:
                OrBit(lcdBuf, 11, 0x04);
                OrBit(lcdBuf, 9, 0x04);
                OrBit(lcdBuf, 7, 0x04);
                OrBit(lcdBuf, 11, 0x02);
                break;
        }

        if (value is int number)
        {
            var clamped = Math.Clamp(number, 0, 999);
            if (clamped >= 100)
                WriteDigitMask(lcdBuf, GpuHundredsIndices, 0x08, SevenSegmentDigitMasks[(clamped / 100) % 10]);
            if (clamped >= 10)
                WriteDigitMask(lcdBuf, GpuTensIndices, 0x10, SevenSegmentDigitMasks[(clamped / 10) % 10]);
            WriteDigitMask(lcdBuf, GpuOnesIndices, 0x20, SevenSegmentDigitMasks[clamped % 10]);
        }
        else
        {
            // Sensor indisponível: exibe "--" sem simular zero.
            WriteDigitMask(lcdBuf, GpuTensIndices, 0x10, DashMask);
            WriteDigitMask(lcdBuf, GpuOnesIndices, 0x20, DashMask);
        }

        WriteBarGraph(lcdBuf, GpuBarSegments, barSourceValue);
    }

    private static void WriteDigitMask(byte[] lcdBuf, int[] segmentIndices, byte bitMask, byte sevenSegmentMask)
    {
        for (var seg = 0; seg < 7; seg++)
        {
            if ((sevenSegmentMask & (1 << seg)) != 0)
                OrBit(lcdBuf, segmentIndices[seg], bitMask);
        }
    }

    private static void WriteBarGraph(byte[] lcdBuf, (int Index, byte Bit)[] barSegments, int? sourceValue)
    {
        if (sourceValue is not int value || value <= 0)
            return;

        var litBars = Math.Clamp((int)Math.Ceiling(value / 10.0), 0, barSegments.Length);
        for (var i = 0; i < litBars; i++)
            OrBit(lcdBuf, barSegments[i].Index, barSegments[i].Bit);
    }

    private static void OrBit(byte[] lcdBuf, int index, byte bit) => lcdBuf[index] |= bit;
}
