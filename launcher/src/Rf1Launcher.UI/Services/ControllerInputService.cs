using System.Runtime.InteropServices;

namespace Rf1Launcher.UI.Services;

public enum ControllerBackend
{
    XInput,
    WinMm
}

public sealed record ControllerDeviceInfo(
    string Id,
    string DisplayName,
    ControllerBackend Backend,
    int DeviceIndex,
    int AxisCount,
    int ButtonCount);

public sealed record ControllerInputSnapshot(
    bool Connected,
    string DeviceName,
    double Steering,       // -1.0 (full left) .. +1.0 (full right)
    double Throttle,       // 0.0 .. 1.0
    double Brake,          // 0.0 .. 1.0
    double Clutch,         // 0.0 .. 1.0
    double[] RawAxes,      // 6 normalized axes [X, Y, Z, R, U, V] in 0..1
    IReadOnlyList<int> PressedButtons);

public sealed record WinMmAxisMapping(
    int SteeringAxis = 0,  // 0=X, 1=Y, 2=Z, 3=R, 4=U, 5=V
    int ThrottleAxis = 1,
    int BrakeAxis = 2,
    int ClutchAxis = 3,
    bool InvertSteering = false,
    bool InvertThrottle = true,
    bool InvertBrake = true,
    bool InvertClutch = true);

/// <summary>
/// Zero-dependency Windows controller reader supporting both XInput gamepads
/// (Xbox / XInput controllers with split LT/RT triggers) and WinMM DirectInput/HID
/// racing wheels, pedals, and joysticks via winmm.dll joyGetPosEx.
/// </summary>
public sealed class ControllerInputService
{
    private const uint JoyReturnAll = 0x000000FF;
    private const uint JoyErrNoError = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint dwPacketNumber;
        public XInputGamepad Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx
    {
        public uint dwSize;
        public uint dwFlags;
        public uint dwXpos;
        public uint dwYpos;
        public uint dwZpos;
        public uint dwRpos;
        public uint dwUpos;
        public uint dwVpos;
        public uint dwButtons;
        public uint dwButtonNumber;
        public uint dwPOV;
        public uint dwReserved1;
        public uint dwReserved2;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JoyCapsW
    {
        public ushort wMid;
        public ushort wPid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint wXmin;
        public uint wXmax;
        public uint wYmin;
        public uint wYmax;
        public uint wZmin;
        public uint wZmax;
        public uint wNumButtons;
        public uint wPeriodMin;
        public uint wPeriodMax;
        public uint wRmin;
        public uint wRmax;
        public uint wUmin;
        public uint wUmax;
        public uint wVmin;
        public uint wVmax;
        public uint wCaps;
        public uint wMaxAxes;
        public uint wNumAxes;
        public uint wMaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szRegKey;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szOEMVxD;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInput14GetState(uint dwUserIndex, out XInputState pState);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInput910GetState(uint dwUserIndex, out XInputState pState);

    [DllImport("winmm.dll")]
    private static extern uint joyGetPosEx(uint uJoyID, ref JoyInfoEx pji);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint joyGetDevCapsW(uint uJoyID, out JoyCapsW pjc, uint cbjc);

    private static bool TryGetXInputState(uint index, out XInputState state)
    {
        try
        {
            return XInput14GetState(index, out state) == 0;
        }
        catch (DllNotFoundException)
        {
            try
            {
                return XInput910GetState(index, out state) == 0;
            }
            catch
            {
                state = default;
                return false;
            }
        }
        catch
        {
            state = default;
            return false;
        }
    }

    public IReadOnlyList<ControllerDeviceInfo> EnumerateDevices()
    {
        var devices = new List<ControllerDeviceInfo>();

        for (uint i = 0; i < 4; i++)
        {
            if (TryGetXInputState(i, out _))
            {
                devices.Add(new ControllerDeviceInfo(
                    Id: $"xinput:{i}",
                    DisplayName: $"XInput Gamepad #{i + 1}",
                    Backend: ControllerBackend.XInput,
                    DeviceIndex: (int)i,
                    AxisCount: 6,
                    ButtonCount: 14));
            }
        }

        var capsSize = (uint)Marshal.SizeOf<JoyCapsW>();
        var infoSize = (uint)Marshal.SizeOf<JoyInfoEx>();
        for (uint id = 0; id < 16; id++)
        {
            var info = new JoyInfoEx { dwSize = infoSize, dwFlags = JoyReturnAll };
            if (joyGetPosEx(id, ref info) != JoyErrNoError)
            {
                continue;
            }

            var name = $"DirectInput / USB Controller #{id + 1}";
            var axes = 6;
            var buttons = 16;
            if (joyGetDevCapsW(id, out var caps, capsSize) == JoyErrNoError)
            {
                if (!string.IsNullOrWhiteSpace(caps.szPname))
                {
                    name = $"{caps.szPname.Trim()} (ID {id + 1})";
                }

                axes = (int)Math.Clamp(caps.wNumAxes, 2, 6);
                buttons = (int)Math.Clamp(caps.wNumButtons, 0, 32);
            }

            devices.Add(new ControllerDeviceInfo(
                Id: $"winmm:{id}",
                DisplayName: name,
                Backend: ControllerBackend.WinMm,
                DeviceIndex: (int)id,
                AxisCount: axes,
                ButtonCount: buttons));
        }

        return devices;
    }

    public ControllerInputSnapshot ReadSnapshot(ControllerDeviceInfo? device, WinMmAxisMapping? mapping = null)
    {
        if (device is null)
        {
            return DisconnectedSnapshot();
        }

        return device.Backend == ControllerBackend.XInput
            ? ReadXInput(device)
            : ReadWinMm(device, mapping ?? new WinMmAxisMapping());
    }

    private static ControllerInputSnapshot ReadXInput(ControllerDeviceInfo device)
    {
        if (!TryGetXInputState((uint)device.DeviceIndex, out var state))
        {
            return DisconnectedSnapshot();
        }

        var pad = state.Gamepad;
        var steer = Math.Clamp(pad.sThumbLX / 32767.0, -1.0, 1.0);
        if (Math.Abs(steer) < 0.03)
        {
            steer = 0.0;
        }

        var throttle = pad.bRightTrigger / 255.0;
        var brake = pad.bLeftTrigger / 255.0;
        var lxNorm = (steer + 1.0) * 0.5;
        var lyNorm = (Math.Clamp(pad.sThumbLY / 32767.0, -1.0, 1.0) + 1.0) * 0.5;
        var rxNorm = (Math.Clamp(pad.sThumbRX / 32767.0, -1.0, 1.0) + 1.0) * 0.5;
        var ryNorm = (Math.Clamp(pad.sThumbRY / 32767.0, -1.0, 1.0) + 1.0) * 0.5;

        var pressed = new List<int>();
        for (var bit = 0; bit < 16; bit++)
        {
            if ((pad.wButtons & (1 << bit)) != 0)
            {
                pressed.Add(bit + 1);
            }
        }

        return new ControllerInputSnapshot(
            Connected: true,
            DeviceName: device.DisplayName,
            Steering: steer,
            Throttle: throttle,
            Brake: brake,
            Clutch: 0.0,
            RawAxes: [lxNorm, lyNorm, brake, throttle, rxNorm, ryNorm],
            PressedButtons: pressed);
    }

    private static ControllerInputSnapshot ReadWinMm(ControllerDeviceInfo device, WinMmAxisMapping mapping)
    {
        var info = new JoyInfoEx
        {
            dwSize = (uint)Marshal.SizeOf<JoyInfoEx>(),
            dwFlags = JoyReturnAll
        };

        if (joyGetPosEx((uint)device.DeviceIndex, ref info) != JoyErrNoError)
        {
            return DisconnectedSnapshot();
        }

        double[] raw =
        [
            Normalize16(info.dwXpos),
            Normalize16(info.dwYpos),
            Normalize16(info.dwZpos),
            Normalize16(info.dwRpos),
            Normalize16(info.dwUpos),
            Normalize16(info.dwVpos)
        ];

        var steerRaw = GetAxis(raw, mapping.SteeringAxis, 0.5);
        var steer = (steerRaw * 2.0) - 1.0;
        if (mapping.InvertSteering)
        {
            steer = -steer;
        }

        var throttle = GetAxis(raw, mapping.ThrottleAxis, mapping.InvertThrottle ? 1.0 : 0.0);
        if (mapping.InvertThrottle)
        {
            throttle = 1.0 - throttle;
        }

        var brake = GetAxis(raw, mapping.BrakeAxis, mapping.InvertBrake ? 1.0 : 0.0);
        if (mapping.InvertBrake)
        {
            brake = 1.0 - brake;
        }

        var clutch = GetAxis(raw, mapping.ClutchAxis, mapping.InvertClutch ? 1.0 : 0.0);
        if (mapping.InvertClutch)
        {
            clutch = 1.0 - clutch;
        }

        var pressed = new List<int>();
        for (var bit = 0; bit < 32; bit++)
        {
            if ((info.dwButtons & (1u << bit)) != 0)
            {
                pressed.Add(bit + 1);
            }
        }

        return new ControllerInputSnapshot(
            Connected: true,
            DeviceName: device.DisplayName,
            Steering: Math.Clamp(steer, -1.0, 1.0),
            Throttle: Math.Clamp(throttle, 0.0, 1.0),
            Brake: Math.Clamp(brake, 0.0, 1.0),
            Clutch: Math.Clamp(clutch, 0.0, 1.0),
            RawAxes: raw,
            PressedButtons: pressed);
    }

    private static double Normalize16(uint value) => Math.Clamp(value / 65535.0, 0.0, 1.0);

    private static double GetAxis(double[] raw, int index, double fallback) =>
        index >= 0 && index < raw.Length ? raw[index] : fallback;

    private static ControllerInputSnapshot DisconnectedSnapshot() => new(
        Connected: false,
        DeviceName: string.Empty,
        Steering: 0.0,
        Throttle: 0.0,
        Brake: 0.0,
        Clutch: 0.0,
        RawAxes: [0.5, 0.5, 0.5, 0.5, 0.5, 0.5],
        PressedButtons: Array.Empty<int>());
}
