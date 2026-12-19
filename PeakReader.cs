using System.Runtime.InteropServices;

namespace EdgeMeter;

// Windows Core Audio endpoint peak meter. No recording or audio files are created.
internal sealed class PeakReader : IDisposable
{
    IAudioMeterInformation? meter;
    IMMDevice? device;
    IMMDeviceEnumerator? enumerator;
    string? deviceId;
    long nextProbe;

    public float[]? Read()
    {
        try
        {
            if (Environment.TickCount64 >= nextProbe)
            {
                nextProbe = Environment.TickCount64 + 2000;
                Probe();
            }
            if (meter == null) return null;
            Marshal.ThrowExceptionForHR(meter.GetMeteringChannelCount(out uint count));
            if (count == 0 || count > 64) return null;
            float[] values = new float[count];
            Marshal.ThrowExceptionForHR(meter.GetChannelsPeakValues(count, values));
            return new[] { values[0], values.Length > 1 ? values[1] : values[0] };
        }
        catch (COMException) { ReleaseDevice(); return null; }
        catch (InvalidCastException) { ReleaseDevice(); return null; }
    }

    void Probe()
    {
        enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out var current));
        try
        {
            Marshal.ThrowExceptionForHR(current.GetId(out string id));
            if (id == deviceId && meter != null) return;
            ReleaseDevice();
            var iid = typeof(IAudioMeterInformation).GUID;
            Marshal.ThrowExceptionForHR(current.Activate(ref iid, 23, IntPtr.Zero, out object instance));
            meter = (IAudioMeterInformation)instance;
            device = current;
            deviceId = id;
            current = null!;
        }
        finally { if (current != null) Marshal.ReleaseComObject(current); }
    }

    void ReleaseDevice()
    {
        if (meter != null) Marshal.ReleaseComObject(meter);
        if (device != null) Marshal.ReleaseComObject(device);
        meter = null; device = null; deviceId = null;
    }
    public void Dispose()
    {
        ReleaseDevice();
        if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        enumerator = null;
    }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumerator { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr callback);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr callback);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(uint access, out IntPtr properties);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out uint state);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
    [PreserveSig] int GetMeteringChannelCount(out uint count);
    [PreserveSig] int GetChannelsPeakValues(uint count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] values);
    [PreserveSig] int QueryHardwareSupport(out uint mask);
}
