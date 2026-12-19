using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Executador.Display;

/// <summary>
/// Transporte USB HID nativo para o visor externo 1st Player RT5 (VID 0x5131, PID 0x2007).
/// Utiliza diretamente a API Win32 HID (setupapi.dll, hid.dll e kernel32.dll), reproduzindo
/// o comportamento do CyUSB/CyHidDevice do software original sem dependências externas.
/// </summary>
public sealed class Rt5HidDisplayTransport : IDisplayTransport
{
    private const int WriteTimeoutMilliseconds = 1000;
    private const int ReconnectCooldownMilliseconds = 1000;
    private const uint HidpStatusSuccess = 0x00110000;
    private const int HidpOutput = 1;

    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private SafeFileHandle? _deviceHandle;
    private string? _devicePath;
    private int _outputReportByteLength;
    private byte _outputReportId;
    private byte _sequenceNumber;
    private DateTimeOffset _lastProbeUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public Rt5HidDisplayTransport()
    {
        State = new DisplayTransportState(
            DisplayConnectionStatus.Disconnected,
            "Aguardando detecção do visor RT5 (USB HID 5131:2007).");
    }

    public DisplayTransportState State { get; private set; }
    public event EventHandler<DisplayTransportState>? StateChanged;

    public async Task SendAsync(DisplayFrame frame, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (_disposed)
            return;

        if (!OperatingSystem.IsWindows())
        {
            UpdateState(new DisplayTransportState(
                DisplayConnectionStatus.Error,
                "Transporte USB HID do visor RT5 disponível apenas no Windows."));
            return;
        }

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            if (!EnsureConnected(forceProbe: false))
                return;

            var payload = Rt5PacketEncoder.EncodeFrame(frame, _sequenceNumber++);
            if (!WriteReport(payload, out var errorCode))
            {
                DisconnectInternal();
                if (EnsureConnected(forceProbe: true) && WriteReport(payload, out errorCode))
                    return;

                DisconnectInternal();
                var win32Message = errorCode != 0
                    ? new Win32Exception(errorCode).Message
                    : "Falha ao gravar relatório HID.";
                UpdateState(new DisplayTransportState(
                    DisplayConnectionStatus.Disconnected,
                    $"Visor RT5 desconectado ou indisponível ({win32Message}). Tentando reconectar..."));
            }
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task TurnOffAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !OperatingSystem.IsWindows())
            return;

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_deviceHandle is { IsInvalid: false, IsClosed: false })
            {
                var shutdownPayload = Rt5PacketEncoder.EncodeShutdown();
                WriteReport(shutdownPayload, out _);
            }
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public string CaptureDiagnostics()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Visor externo 1st Player RT5 (USB HID) ===");
        sb.AppendLine($"Alvo esperado: VID=0x{Rt5PacketEncoder.VendorId:X4} PID=0x{Rt5PacketEncoder.ProductId:X4}");
        sb.AppendLine($"Estado atual: {State.Status} — {State.Message}");
        if (!string.IsNullOrWhiteSpace(_devicePath))
            sb.AppendLine($"Caminho ativo: {_devicePath} (OutputReportByteLength={_outputReportByteLength}, ReportID=0x{_outputReportId:X2})");

        if (!OperatingSystem.IsWindows())
        {
            sb.AppendLine("Enumeração HID indisponível fora do Windows.");
            return sb.ToString();
        }

        try
        {
            var matched = EnumerateMatchingHidDevices();
            sb.AppendLine($"Interfaces HID encontradas com VID 0x{Rt5PacketEncoder.VendorId:X4} / PID 0x{Rt5PacketEncoder.ProductId:X4}: {matched.Count}");
            foreach (var info in matched)
            {
                sb.AppendLine($"  - {info.DevicePath} | OutputLen={info.OutputReportByteLength} | InputLen={info.InputReportByteLength} | ReportID=0x{info.OutputReportId:X2} | UsagePage=0x{info.UsagePage:X4} | Usage=0x{info.Usage:X4} | AcessoEscrita={info.CanOpenForWrite}");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"Erro ao enumerar interfaces HID: {ex.Message}");
        }

        return sb.ToString();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        try
        {
            await TurnOffAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Melhor esforço no encerramento.
        }

        await _ioGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            DisconnectInternal();
        }
        finally
        {
            _ioGate.Release();
            _ioGate.Dispose();
        }
    }

    private bool EnsureConnected(bool forceProbe)
    {
        if (_deviceHandle is { IsInvalid: false, IsClosed: false })
            return true;

        var now = DateTimeOffset.UtcNow;
        if (!forceProbe && (now - _lastProbeUtc).TotalMilliseconds < ReconnectCooldownMilliseconds)
            return false;

        _lastProbeUtc = now;

        if (TryOpenRt5Device(out var handle, out var path, out var outputLen, out var reportId, out var failureDetail))
        {
            _deviceHandle = handle;
            _devicePath = path;
            _outputReportByteLength = outputLen;
            _outputReportId = reportId;
            UpdateState(new DisplayTransportState(
                DisplayConnectionStatus.Connected,
                $"Visor RT5 conectado (USB HID {Rt5PacketEncoder.VendorId:X4}:{Rt5PacketEncoder.ProductId:X4}, relatório {outputLen} B).",
                path));
            return true;
        }

        UpdateState(new DisplayTransportState(
            DisplayConnectionStatus.Disconnected,
            failureDetail));
        return false;
    }

    private void DisconnectInternal()
    {
        if (_deviceHandle is not null)
        {
            _deviceHandle.Dispose();
            _deviceHandle = null;
        }

        _devicePath = null;
        _outputReportByteLength = 0;
        _outputReportId = 0;
    }

    [SupportedOSPlatform("windows")]
    private bool WriteReport(byte[] payload, out int lastError)
    {
        lastError = 0;
        if (_deviceHandle is null || _deviceHandle.IsInvalid || _deviceHandle.IsClosed || _outputReportByteLength <= 1)
            return false;

        var report = new byte[_outputReportByteLength];
        report[0] = _outputReportId;
        var copyLen = Math.Min(payload.Length, _outputReportByteLength - 1);
        Buffer.BlockCopy(payload, 0, report, 1, copyLen);

        using var waitEvent = new ManualResetEvent(false);
        var reportPtr = Marshal.AllocHGlobal(report.Length);
        var overlappedSize = Marshal.SizeOf<NativeOverlapped>();
        var overlappedPtr = Marshal.AllocHGlobal(overlappedSize);
        try
        {
            Marshal.Copy(report, 0, reportPtr, report.Length);
            var overlapped = new NativeOverlapped
            {
                EventHandle = waitEvent.SafeWaitHandle.DangerousGetHandle()
            };
            Marshal.StructureToPtr(overlapped, overlappedPtr, fDeleteOld: false);

            if (WriteFile(_deviceHandle, reportPtr, (uint)report.Length, out _, overlappedPtr))
                return true;

            lastError = Marshal.GetLastWin32Error();
            if (lastError != ErrorIoPending)
                return false;

            if (waitEvent.WaitOne(WriteTimeoutMilliseconds))
            {
                if (GetOverlappedResult(_deviceHandle, overlappedPtr, out _, wait: false))
                    return true;

                lastError = Marshal.GetLastWin32Error();
                return false;
            }

            CancelIoEx(_deviceHandle, overlappedPtr);
            // Aguarda o kernel finalizar o cancelamento antes de liberar reportPtr/overlappedPtr.
            GetOverlappedResult(_deviceHandle, overlappedPtr, out _, wait: true);
            lastError = ErrorSemTimeout;
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(overlappedPtr);
            Marshal.FreeHGlobal(reportPtr);
        }
    }

    private void UpdateState(DisplayTransportState next)
    {
        if (State == next)
            return;

        State = next;
        StateChanged?.Invoke(this, next);
    }

    private static bool TryOpenRt5Device(
        out SafeFileHandle? deviceHandle,
        out string? devicePath,
        out int outputReportByteLength,
        out byte outputReportId,
        out string failureDetail)
    {
        deviceHandle = null;
        devicePath = null;
        outputReportByteLength = 0;
        outputReportId = 0;

        var candidates = EnumerateMatchingHidDevices();
        if (candidates.Count == 0)
        {
            failureDetail = $"Visor RT5 (VID {Rt5PacketEncoder.VendorId:X4} / PID {Rt5PacketEncoder.ProductId:X4}) não encontrado. Verifique o cabo USB interno do gabinete.";
            return false;
        }

        // Prioriza a interface com relatório de saída >= 65 bytes (1 byte ReportID + 64 bytes payload),
        // como no CyHidDevice do software original.
        var ordered = candidates
            .OrderByDescending(c => c.OutputReportByteLength >= Rt5PacketEncoder.PayloadLength + 1)
            .ThenByDescending(c => c.OutputReportByteLength)
            .ToList();

        var lastWin32Error = 0;
        foreach (var candidate in ordered)
        {
            if (candidate.OutputReportByteLength <= 1)
                continue;

            var handle = CreateFile(
                candidate.DevicePath,
                GenericRead | GenericWrite,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                FileFlagOverlapped,
                IntPtr.Zero);

            if (!handle.IsInvalid)
            {
                deviceHandle = handle;
                devicePath = candidate.DevicePath;
                outputReportByteLength = candidate.OutputReportByteLength;
                outputReportId = candidate.OutputReportId;
                failureDetail = string.Empty;
                return true;
            }

            lastWin32Error = Marshal.GetLastWin32Error();
            handle.Dispose();
        }

        var errorHint = lastWin32Error != 0
            ? $" ({new Win32Exception(lastWin32Error).Message})"
            : string.Empty;
        failureDetail = $"Visor RT5 detectado, mas não foi possível abrir acesso de escrita USB HID{errorHint}. Feche o aplicativo original da 1st Player se estiver aberto.";
        return false;
    }

    private sealed record HidCandidate(
        string DevicePath,
        int OutputReportByteLength,
        int InputReportByteLength,
        byte OutputReportId,
        ushort UsagePage,
        ushort Usage,
        bool CanOpenForWrite);

    private static List<HidCandidate> EnumerateMatchingHidDevices()
    {
        var results = new List<HidCandidate>();

        HidD_GetHidGuid(out var hidGuid);
        var deviceInfoSet = SetupDiGetClassDevs(
            ref hidGuid,
            IntPtr.Zero,
            IntPtr.Zero,
            DigcfPresent | DigcfDeviceInterface);

        if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == InvalidHandleValue)
            return results;

        try
        {
            var interfaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };

            for (uint index = 0; SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref hidGuid, index, ref interfaceData); index++)
            {
                var path = GetDevicePath(deviceInfoSet, ref interfaceData);
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                // Abre primeiro com acesso 0 (consulta de atributos) para identificar VID/PID sem exigir exclusividade.
                using var queryHandle = CreateFile(
                    path,
                    0,
                    FileShareRead | FileShareWrite,
                    IntPtr.Zero,
                    OpenExisting,
                    0,
                    IntPtr.Zero);

                if (queryHandle.IsInvalid)
                    continue;

                var attributes = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(queryHandle, ref attributes))
                    continue;

                if (attributes.VendorID != Rt5PacketEncoder.VendorId || attributes.ProductID != Rt5PacketEncoder.ProductId)
                    continue;

                if (!TryReadHidCapabilities(queryHandle, out var caps, out var outputReportId))
                    continue;

                using var writeTestHandle = CreateFile(
                    path,
                    GenericRead | GenericWrite,
                    FileShareRead | FileShareWrite,
                    IntPtr.Zero,
                    OpenExisting,
                    FileFlagOverlapped,
                    IntPtr.Zero);

                results.Add(new HidCandidate(
                    path,
                    caps.OutputReportByteLength,
                    caps.InputReportByteLength,
                    outputReportId,
                    caps.UsagePage,
                    caps.Usage,
                    !writeTestHandle.IsInvalid));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return results;
    }

    private static string? GetDevicePath(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA interfaceData)
    {
        SetupDiGetDeviceInterfaceDetail(
            deviceInfoSet,
            ref interfaceData,
            IntPtr.Zero,
            0,
            out var requiredSize,
            IntPtr.Zero);

        if (requiredSize == 0)
            return null;

        var detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
        try
        {
            // Em Win32 Unicode: cbSize é 8 em 64-bit e 6 em 32-bit.
            Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(
                deviceInfoSet,
                ref interfaceData,
                detailBuffer,
                requiredSize,
                out _,
                IntPtr.Zero))
            {
                return null;
            }

            return Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
        }
        finally
        {
            Marshal.FreeHGlobal(detailBuffer);
        }
    }

    private static bool TryReadHidCapabilities(
        SafeFileHandle handle,
        out HIDP_CAPS caps,
        out byte outputReportId)
    {
        caps = default;
        outputReportId = 0;

        if (!HidD_GetPreparsedData(handle, out var preparsedData) || preparsedData == IntPtr.Zero)
            return false;

        try
        {
            if (HidP_GetCaps(preparsedData, out caps) != HidpStatusSuccess)
                return false;

            // Segue exatamente a ordem do CyHidReport::.ctor (ButtonCaps e depois ValueCaps).
            if (caps.NumberOutputButtonCaps > 0)
            {
                var count = caps.NumberOutputButtonCaps;
                var btnCaps = new HIDP_BTN_VAL_CAPS[count];
                if (HidP_GetButtonCaps(HidpOutput, btnCaps, ref count, preparsedData) == HidpStatusSuccess && count > 0)
                    outputReportId = btnCaps[count - 1].ReportID;
            }

            if (caps.NumberOutputValueCaps > 0)
            {
                var count = caps.NumberOutputValueCaps;
                var valCaps = new HIDP_BTN_VAL_CAPS[count];
                if (HidP_GetValueCaps(HidpOutput, valCaps, ref count, preparsedData) == HidpStatusSuccess && count > 0)
                    outputReportId = valCaps[count - 1].ReportID;
            }

            return true;
        }
        finally
        {
            HidD_FreePreparsedData(preparsedData);
        }
    }

    #region Win32 P/Invoke

    private static readonly IntPtr InvalidHandleValue = new(-1);
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int ErrorIoPending = 997;
    private const int ErrorSemTimeout = 121;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_BTN_VAL_CAPS
    {
        public ushort UsagePage;
        public byte ReportID;
        public byte IsAlias;
        public ushort BitField;
        public ushort LinkCollection;
        public ushort LinkUsage;
        public ushort LinkUsagePage;
        public byte IsRange;
        public byte IsStringRange;
        public byte IsDesignatorRange;
        public byte IsAbsolute;
        public byte HasNull;
        public byte Reserved;
        public ushort BitSize;
        public ushort ReportCount;
        public ushort Reserved2_0;
        public ushort Reserved2_1;
        public ushort Reserved2_2;
        public ushort Reserved2_3;
        public ushort Reserved2_4;
        public uint UnitsExp;
        public uint Units;
        public int LogicalMin;
        public int LogicalMax;
        public int PhysicalMin;
        public int PhysicalMax;
        public ushort UsageMin;
        public ushort UsageMax;
        public ushort StringMin;
        public ushort StringMax;
        public ushort DesignatorMin;
        public ushort DesignatorMax;
        public ushort DataIndexMin;
        public ushort DataIndexMax;
    }

    [DllImport("hid.dll", SetLastError = true)]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern uint HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern uint HidP_GetButtonCaps(
        int reportType,
        [Out] HIDP_BTN_VAL_CAPS[] buttonCaps,
        ref ushort buttonCapsLength,
        IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern uint HidP_GetValueCaps(
        int reportType,
        [Out] HIDP_BTN_VAL_CAPS[] valueCaps,
        ref ushort valueCapsLength,
        IntPtr preparsedData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid,
        IntPtr enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(
        SafeFileHandle fileHandle,
        IntPtr buffer,
        uint numberOfBytesToWrite,
        out uint numberOfBytesWritten,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(
        SafeFileHandle fileHandle,
        IntPtr overlapped,
        out uint numberOfBytesTransferred,
        [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle fileHandle, IntPtr overlapped);

    #endregion
}
