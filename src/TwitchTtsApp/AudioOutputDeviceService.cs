using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TwitchTtsApp;

public sealed record AudioOutputDeviceOption(int DeviceNumber, string Name, string DisplayName);

public static class AudioOutputDeviceService
{
    public static IReadOnlyList<AudioOutputDeviceOption> Enumerate()
    {
        var devices = new List<AudioOutputDeviceOption>
        {
            new(-1, "", "Predeterminada de Windows")
        };

        var deviceCount = WaveOutGetNumDevs();
        for (uint index = 0; index < deviceCount; index++)
        {
            var result = WaveOutGetDevCaps(
                new UIntPtr(index),
                out var capabilities,
                (uint)Marshal.SizeOf<WaveOutCapabilities>());
            if (result != 0)
                throw new Win32Exception((int)result, "No se pudo leer un dispositivo de salida.");

            var name = capabilities.ProductName;
            devices.Add(new AudioOutputDeviceOption(
                (int)index,
                name,
                $"{name} (dispositivo {index + 1})"));
        }

        return devices;
    }

    public static int ResolveDeviceNumber(AppConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.AudioOutputDeviceName))
            return -1;

        var devices = Enumerate().Where(device => device.DeviceNumber >= 0).ToList();
        var selected = devices.FirstOrDefault(device =>
            device.DeviceNumber == config.AudioOutputDeviceNumber &&
            device.Name.Equals(config.AudioOutputDeviceName, StringComparison.OrdinalIgnoreCase));
        selected ??= devices.FirstOrDefault(device =>
            device.Name.Equals(config.AudioOutputDeviceName, StringComparison.OrdinalIgnoreCase));

        if (selected is null)
            throw new InvalidOperationException(
                $"La salida de audio «{config.AudioOutputDeviceName}» ya no está disponible. Elegí otra en la pestaña Audio.");

        config.AudioOutputDeviceNumber = selected.DeviceNumber;
        return selected.DeviceNumber;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveOutCapabilities
    {
        public ushort ManufacturerId;
        public ushort ProductId;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ProductName;
        public uint SupportedFormats;
        public ushort Channels;
        public ushort Reserved;
        public uint Support;
    }

    [DllImport("winmm.dll", EntryPoint = "waveOutGetNumDevs")]
    private static extern uint WaveOutGetNumDevs();

    [DllImport("winmm.dll", EntryPoint = "waveOutGetDevCapsW", CharSet = CharSet.Unicode)]
    private static extern uint WaveOutGetDevCaps(
        UIntPtr deviceNumber,
        out WaveOutCapabilities capabilities,
        uint capabilitiesSize);
}
