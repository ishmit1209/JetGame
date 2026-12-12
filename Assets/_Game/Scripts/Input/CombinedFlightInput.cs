using System;
using System.Collections.Generic;
using System.Text;
using JetCombat.Flight;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace JetCombat.Input
{
    /// <summary>Merges keyboard/mouse input with calibrated controls from a connected HID device.</summary>
    [DefaultExecutionOrder(-30)]
    public sealed class CombinedFlightInput : MonoBehaviour, IFlightInput
    {
        private const string PrefPrefix = "JetCombat.Controller.";
        [SerializeField] private JoystickFlightInputData settings;
        [SerializeField] private bool showDebugPanel;

        private sealed class AxisCalibration
        {
            public AxisControl control;
            public string path;
            public string prefKey;
            public float center, min, max, seenMin, seenMax, previous, motionAnchor;
            public bool hasMoved;
        }

        private struct SerialCalibration
        {
            public float center, min, max, seenMin, seenMax;
            public bool hasMoved;
        }

        private readonly List<InputControl> allControls = new List<InputControl>(64);
        private readonly List<AxisCalibration> axes = new List<AxisCalibration>(16);
        private readonly Dictionary<string, AxisCalibration> axesByPath = new Dictionary<string, AxisCalibration>(StringComparer.Ordinal);
        private readonly Dictionary<string, InputControl> controlsByPath = new Dictionary<string, InputControl>(StringComparer.Ordinal);
        private readonly bool[] buttonPressed = new bool[Enum.GetValues(typeof(JoystickButtonAction)).Length];
        private readonly bool[] buttonDown = new bool[Enum.GetValues(typeof(JoystickButtonAction)).Length];
        private readonly bool[] buttonLast = new bool[Enum.GetValues(typeof(JoystickButtonAction)).Length];
        private readonly StringBuilder debugBuilder = new StringBuilder(2048);
        private Vector2 debugScroll;
        private InputDevice device;
        private bool needsDeviceRefresh;
        private string debugText = "No joystick, gamepad, or HID controller detected";
        private float debugRefreshAt, saveAt;
        private bool calibrationDirty;
        private float pitchValue, rollValue, yawValue, throttleValue, pointerXValue, pointerYValue;
        private bool pitchActive, rollActive, yawActive, throttleActive, pointerXActive, pointerYActive;
        private ArduinoHOTAS serial;
        private readonly SerialCalibration[] serialCalibration = new SerialCalibration[4];
        private readonly float[] serialRaw = new float[4];
        private bool guidedCalibration;
        private bool guidedCalibrationCentreConfirmed;
        private float guidedCalibrationEndsAt;
        private readonly float[] guidedSerialMin = new float[4];
        private readonly float[] guidedSerialMax = new float[4];
        private bool pointerFallbackConfigured;

        public JoystickFlightInputData Settings => settings;
        public string DetectedDeviceName => device != null ? device.displayName : "None";
        public int DetectedDeviceId => device != null ? device.deviceId : -1;
        public int AxisControlCount => axes.Count + (SerialConnected ? 4 : 0);
        public int AllControlCount => allControls.Count;
        public int CalibrationResetVersion { get; private set; }
        public bool SerialConnected => serial != null && serial.Connected;
        public string SerialPort => serial != null ? serial.ActivePort : string.Empty;
        public int SerialBaud => serial != null ? serial.baudRate : settings != null ? settings.serialBaudRate : 0;
        public string SerialLastRawLine => serial != null ? serial.LastRawLine : string.Empty;
        public bool IsGuidedCalibrating => guidedCalibration;
        public bool IsGuidedCalibrationCentrePending => guidedCalibration && !guidedCalibrationCentreConfirmed;
        public float GuidedCalibrationSecondsRemaining => guidedCalibrationCentreConfirmed ? Mathf.Max(0f, guidedCalibrationEndsAt - Time.unscaledTime) : 0f;

        public void Configure(JoystickFlightInputData data)
        {
            settings = data;
            pointerFallbackConfigured = false;
            serial = ArduinoHOTAS.Instance;
            if (serial != null) serial.Configure(settings);
            LoadSavedBindings();
            RebuildAxisMap();
            ConfigurePointerFallback();
            LoadSerialCalibration();
        }

        public string GetAxisPath(int index)
        {
            if (index >= 0 && index < axes.Count) return axes[index].path;
            int serialIndex = index - axes.Count;
            return serialIndex >= 0 && serialIndex < 4 ? "serial://" + (SerialAxis)serialIndex : string.Empty;
        }
        public string GetAxisDisplayName(int index)
        {
            if (index >= 0 && index < axes.Count) return axes[index].control.displayName;
            int serialIndex = index - axes.Count;
            return serialIndex >= 0 && serialIndex < 4 ? "Arduino " + (SerialAxis)serialIndex : string.Empty;
        }
        public float GetAxisRawValue(int index)
        {
            if (index >= 0 && index < axes.Count) return axes[index].control.ReadValue();
            int serialIndex = index - axes.Count;
            return serialIndex >= 0 && serialIndex < 4 ? serialRaw[serialIndex] : 0f;
        }
        public float GetBindMovementThreshold(int index)
        {
            if (index < 0 || index >= axes.Count + 4) return float.PositiveInfinity;
            if (index >= axes.Count) return 0.04f;
            AxisCalibration axis = axes[index];
            float span = Mathf.Max(0.0001f, axis.max - axis.min);
            return Mathf.Max(span <= 2f ? 0.04f : 2f, span * 0.01f);
        }
        public string GetControlPath(int index) => index >= 0 && index < allControls.Count ? allControls[index].path : string.Empty;
        public string GetControlDisplayName(int index) => index >= 0 && index < allControls.Count ? allControls[index].displayName : string.Empty;

        public bool TryGetControlRawValue(int index, out string value)
        {
            value = string.Empty;
            if (index < 0 || index >= allControls.Count) return false;
            InputControl control = allControls[index];
            try
            {
                if (control is AxisControl axis)
                {
                    value = axis.ReadUnprocessedValue().ToString("0.000");
                    return true;
                }
                object raw = control.ReadValueAsObject();
                value = raw != null ? raw.ToString() : "null";
                return true;
            }
            catch (InvalidOperationException)
            {
                value = "unavailable";
                return false;
            }
        }

        public float GetMappedValue(FlightAxisAction action)
        {
            JoystickAxisMapping mapping = GetMapping(action);
            return TryReadMapping(mapping, out float value) ? value : 0f;
        }

        public float GetMappedRawValue(FlightAxisAction action)
        {
            JoystickAxisMapping mapping = GetMapping(action);
            if (mapping == null) return 0f;
            if (mapping.useSerial) return serialRaw[(int)mapping.serialAxis];
            return axesByPath.TryGetValue(mapping.controlPath, out AxisCalibration axis) ? axis.control.ReadValue() : 0f;
        }

        public void BeginGuidedCalibration()
        {
            guidedCalibration = true;
            guidedCalibrationCentreConfirmed = false;
        }

        public void ConfirmGuidedCalibrationCentre()
        {
            if (!guidedCalibration || guidedCalibrationCentreConfirmed) return;
            for (int i = 0; i < axes.Count; i++)
            {
                AxisCalibration axis = axes[i];
                axis.center = axis.control.ReadValue();
                axis.seenMin = axis.seenMax = axis.center;
                axis.hasMoved = false;
            }
            for (int i = 0; i < 4; i++)
            {
                SerialCalibration calibration = serialCalibration[i];
                if (!SerialConnected)
                {
                    guidedSerialMin[i] = calibration.min;
                    guidedSerialMax[i] = calibration.max;
                    continue;
                }
                float raw = serialRaw[i];
                calibration.center = raw;
                calibration.seenMin = calibration.seenMax = raw;
                calibration.hasMoved = false;
                serialCalibration[i] = calibration;
                guidedSerialMin[i] = guidedSerialMax[i] = raw;
            }
            guidedCalibrationCentreConfirmed = true;
            guidedCalibrationEndsAt = Time.unscaledTime + 5f;
        }

        public void FinishGuidedCalibration()
        {
            if (!guidedCalibration) return;
            for (int i = 0; i < axes.Count; i++)
            {
                AxisCalibration axis = axes[i];
                float min = Mathf.Min(axis.seenMin, axis.control.ReadValue());
                float max = Mathf.Max(axis.seenMax, axis.control.ReadValue());
                if (max - axis.center > 0.0001f) axis.max = max;
                if (axis.center - min > 0.0001f) axis.min = min;
                axis.hasMoved = false;
                PlayerPrefs.SetInt(axis.prefKey + ".guided", 1);
            }
            for (int i = 0; i < 4; i++)
            {
                SerialCalibration calibration = serialCalibration[i];
                if (guidedSerialMax[i] - calibration.center > 0.0001f) calibration.max = guidedSerialMax[i];
                if (calibration.center - guidedSerialMin[i] > 0.0001f) calibration.min = guidedSerialMin[i];
                calibration.hasMoved = false;
                serialCalibration[i] = calibration;
                PlayerPrefs.SetInt(SerialPrefKey((SerialAxis)i) + ".guided", 1);
                SyncSerialMapping((SerialAxis)i, calibration);
            }
            guidedCalibration = false;
            guidedCalibrationCentreConfirmed = false;
            calibrationDirty = true;
            SaveCalibration();
        }

        public bool TryBindAxis(FlightAxisAction action, int axisIndex)
        {
            if (axisIndex < 0 || axisIndex >= AxisControlCount || settings == null) return false;
            JoystickAxisMapping mapping = GetMapping(action);
            if (mapping == null) return false;

            if (axisIndex >= axes.Count)
            {
                int serialIndex = axisIndex - axes.Count;
                if (!SerialConnected || serialIndex < 0 || serialIndex >= 4) return false;
                mapping.useSerial = true;
                mapping.serialAxis = (SerialAxis)serialIndex;
                mapping.controlPath = "serial://" + mapping.serialAxis;
                mapping.calibrated = true;
                SerialCalibration serialAxis = serialCalibration[serialIndex];
                mapping.center = serialAxis.center;
                mapping.min = serialAxis.min;
                mapping.max = serialAxis.max;
                SaveBinding(action, mapping);
                return true;
            }

            AxisCalibration calibration = axes[axisIndex];
            mapping.useSerial = false;

            mapping.controlPath = calibration.path;
            mapping.center = calibration.center;
            mapping.min = calibration.min;
            mapping.max = calibration.max;
            mapping.calibrated = true;
            SaveBinding(action, mapping);
            return true;
        }

        public void SetInvert(FlightAxisAction action, bool invert)
        {
            JoystickAxisMapping mapping = GetMapping(action);
            if (mapping == null) return;
            mapping.invert = invert;
            PlayerPrefs.SetInt(BindingPrefKey(action, "invert"), invert ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void OnEnable()
        {
            InputSystem.onDeviceChange += HandleDeviceChange;
            RefreshDevice();
        }

        private void OnDisable()
        {
            InputSystem.onDeviceChange -= HandleDeviceChange;
            if (calibrationDirty) SaveCalibration();
            device = null;
            allControls.Clear();
            axes.Clear();
            axesByPath.Clear();
            controlsByPath.Clear();
            Array.Clear(buttonPressed, 0, buttonPressed.Length);
            Array.Clear(buttonDown, 0, buttonDown.Length);
            Array.Clear(buttonLast, 0, buttonLast.Length);
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.f7Key.wasPressedThisFrame) showDebugPanel = !showDebugPanel;
                if (keyboard.f5Key.wasPressedThisFrame) ResetCalibration();
            }

            RefreshDeviceIfNeeded();
            serial = serial != null ? serial : ArduinoHOTAS.Instance;
            if (serial != null && settings != null) serial.Configure(settings);
            SampleSerial();
            SampleAxes();
            if (guidedCalibration && guidedCalibrationCentreConfirmed)
            {
                for (int i = 0; i < axes.Count; i++)
                {
                    float raw = axes[i].control.ReadValue();
                    axes[i].seenMin = Mathf.Min(axes[i].seenMin, raw);
                    axes[i].seenMax = Mathf.Max(axes[i].seenMax, raw);
                }
                for (int i = 0; i < 4; i++)
                {
                    guidedSerialMin[i] = Mathf.Min(guidedSerialMin[i], serialRaw[i]);
                    guidedSerialMax[i] = Mathf.Max(guidedSerialMax[i], serialRaw[i]);
                }
                if (Time.unscaledTime >= guidedCalibrationEndsAt) FinishGuidedCalibration();
            }
            pitchValue = ReadMapping(settings != null ? settings.pitch : null, out pitchActive);
            rollValue = ReadMapping(settings != null ? settings.roll : null, out rollActive);
            yawValue = ReadMapping(settings != null ? settings.yaw : null, out yawActive);
            throttleValue = ReadMapping(settings != null ? settings.throttle : null, out throttleActive);
            pointerXValue = ReadMapping(settings != null ? settings.pointerX : null, out pointerXActive);
            pointerYValue = ReadMapping(settings != null ? settings.pointerY : null, out pointerYActive);

            for (int i = 0; i < buttonPressed.Length; i++)
            {
                buttonLast[i] = buttonPressed[i];
                buttonPressed[i] = IsMappedButtonPressed((JoystickButtonAction)i);
                buttonDown[i] = buttonPressed[i] && !buttonLast[i];
            }

            if (calibrationDirty && Time.unscaledTime >= saveAt) SaveCalibration();
            if (showDebugPanel && Time.unscaledTime >= debugRefreshAt)
            {
                debugRefreshAt = Time.unscaledTime + 0.15f;
                BuildDebugText();
            }
        }

        public FlightControlInput Combine(in FlightControlInput keyboardAndMouse, float jetThrottleResponseRate)
        {
            FlightControlInput result = keyboardAndMouse;
            if (pitchActive) result.Pitch = pitchValue;
            if (rollActive) result.Roll = rollValue;
            if (yawActive) result.Yaw = yawValue;
            if (throttleActive)
            {
                JoystickAxisMapping throttleMapping = settings != null ? settings.throttle : null;
                if (throttleMapping != null && throttleMapping.useSerial && settings.serialThrottleMode == SerialThrottleMode.AbsolutePot)
                {
                    result.HasAbsoluteThrottle = true;
                    result.AbsoluteThrottle = Mathf.Clamp01((throttleValue + 1f) * 0.5f);
                    result.ThrottleDelta = 0f;
                }
                else
                {
                    float responseRate = Mathf.Max(0.05f, jetThrottleResponseRate);
                    float rate = throttleMapping != null && throttleMapping.useSerial ? settings.serialThrottleRatePerSecond : settings.throttleRatePerSecond;
                    result.ThrottleDelta = throttleValue * rate / responseRate;
                }
            }
            result.Airbrake |= IsButtonPressed(JoystickButtonAction.Airbrake);
            return result;
        }

        public Vector2 ReadPointerDelta(float deltaTime)
        {
            float deadZone = settings != null ? settings.pointerDeadZone : 0.08f;
            float x = ApplyPointerDeadZone(pointerXActive ? pointerXValue : 0f, deadZone);
            float y = ApplyPointerDeadZone(pointerYActive ? pointerYValue : 0f, deadZone);
            float speed = settings != null ? settings.pointerSpeedPixelsPerSecond : 500f;
            return new Vector2(x, y) * (speed * deltaTime);
        }

        private static float ApplyPointerDeadZone(float value, float deadZone)
        {
            float magnitude = Mathf.Abs(value);
            if (magnitude <= deadZone) return 0f;
            magnitude = Mathf.InverseLerp(deadZone, 1f, magnitude);
            return Mathf.Sign(value) * magnitude;
        }

        public bool IsButtonPressed(JoystickButtonAction action) => buttonPressed[(int)action];
        public bool WasButtonPressedThisFrame(JoystickButtonAction action) => buttonDown[(int)action];

        public void ResetCalibration()
        {
            for (int i = 0; i < Enum.GetValues(typeof(FlightAxisAction)).Length; i++)
            {
                JoystickAxisMapping mapping = GetMapping((FlightAxisAction)i);
                if (mapping != null) mapping.calibrated = false;
            }
            for (int i = 0; i < axes.Count; i++)
            {
                PlayerPrefs.DeleteKey(axes[i].prefKey + ".center");
                PlayerPrefs.DeleteKey(axes[i].prefKey + ".min");
                PlayerPrefs.DeleteKey(axes[i].prefKey + ".max");
                PlayerPrefs.DeleteKey(axes[i].prefKey + ".seenMin");
                PlayerPrefs.DeleteKey(axes[i].prefKey + ".seenMax");
                PlayerPrefs.DeleteKey(axes[i].prefKey + ".guided");
                InitializeCalibration(axes[i], true);
            }
            if (serial != null && serial.Connected)
            {
                for (int i = 0; i < 4; i++)
                {
                    SerialAxis axis = (SerialAxis)i;
                    float raw = SerialRawValue(axis);
                    SerialCalibration calibration = serialCalibration[i];
                    calibration.center = raw;
                    calibration.min = axis == SerialAxis.Throttle ? 0f : -1f;
                    calibration.max = 1f;
                    calibration.seenMin = raw;
                    calibration.seenMax = raw;
                    calibration.hasMoved = false;
                    serialCalibration[i] = calibration;
                    string key = SerialPrefKey(axis);
                    PlayerPrefs.SetFloat(key + ".center", calibration.center);
                    PlayerPrefs.SetFloat(key + ".min", calibration.min);
                    PlayerPrefs.SetFloat(key + ".max", calibration.max);
                    PlayerPrefs.SetFloat(key + ".seenMin", calibration.seenMin);
                    PlayerPrefs.SetFloat(key + ".seenMax", calibration.seenMax);
                    PlayerPrefs.DeleteKey(key + ".guided");
                }
                for (int i = 0; i < Enum.GetValues(typeof(FlightAxisAction)).Length; i++)
                {
                    JoystickAxisMapping mapping = GetMapping((FlightAxisAction)i);
                    if (mapping == null || !mapping.useSerial) continue;
                    SerialCalibration calibration = serialCalibration[(int)mapping.serialAxis];
                    mapping.center = calibration.center;
                    mapping.min = calibration.min;
                    mapping.max = calibration.max;
                    mapping.calibrated = true;
                }
            }
            for (int i = 0; i < Enum.GetValues(typeof(FlightAxisAction)).Length; i++)
            {
                JoystickAxisMapping mapping = GetMapping((FlightAxisAction)i);
                if (mapping == null) continue;
                AxisCalibration axis;
                if (axesByPath.TryGetValue(mapping.controlPath ?? string.Empty, out axis))
                {
                    mapping.center = axis.center;
                    mapping.min = axis.min;
                    mapping.max = axis.max;
                }
            }
            PlayerPrefs.Save();
            CalibrationResetVersion++;
        }

        private void SampleAxes()
        {
            for (int i = 0; i < axes.Count; i++)
            {
                AxisCalibration axis = axes[i];
                float raw = axis.control.ReadValue();
                if (raw < axis.seenMin)
                {
                    axis.seenMin = raw;
                    calibrationDirty = true;
                }
                if (raw > axis.seenMax)
                {
                    axis.seenMax = raw;
                    calibrationDirty = true;
                }
                float range = Mathf.Max(0.0001f, axis.max - axis.min);
                float threshold = Mathf.Max(range <= 2f ? 0.006f : 2f, range * 0.002f);
                if (!axis.hasMoved && Mathf.Abs(raw - axis.motionAnchor) >= threshold)
                {
                    axis.hasMoved = true;
                    axis.motionAnchor = raw;
                }
                else if (axis.hasMoved && Mathf.Abs(raw - axis.motionAnchor) >= threshold)
                {
                    axis.motionAnchor = raw;
                }

                axis.previous = raw;
            }
            if (calibrationDirty && saveAt <= 0f) saveAt = Time.unscaledTime + 0.75f;
        }

        private float ReadMapping(JoystickAxisMapping mapping, out bool active)
        {
            active = false;
            if (!TryReadMapping(mapping, out float value)) return 0f;
            active = true;
            return value;
        }

        private bool TryReadMapping(JoystickAxisMapping mapping, out float value)
        {
            value = 0f;
            if (mapping != null && mapping.useSerial) return TryReadSerialMapping(mapping, out value);
            if (mapping == null || string.IsNullOrEmpty(mapping.controlPath) ||
                !axesByPath.TryGetValue(mapping.controlPath, out AxisCalibration axis) || !axis.hasMoved)
                return false;

            float raw = axis.control.ReadValue();
            float centered = raw - axis.center;
            float span = centered >= 0f ? axis.max - axis.center : axis.center - axis.min;
            if (span <= 0.0001f) return false;
            float normalized = Mathf.Clamp(centered / span, -1f, 1f);
            float magnitude = Mathf.Abs(normalized);
            if (magnitude <= mapping.deadZone) return false;
            magnitude = Mathf.InverseLerp(mapping.deadZone, 1f, magnitude);
            float expo = Mathf.Clamp01(mapping.expo);
            magnitude = Mathf.Pow(magnitude, 1f + expo) * Mathf.Min(1f, mapping.sensitivity);
            value = Mathf.Clamp(Mathf.Sign(normalized) * magnitude, -1f, 1f);
            if (mapping.invert) value = -value;
            return Mathf.Abs(value) > 0.0001f;
        }

        private void LoadSerialCalibration()
        {
            for (int i = 0; i < 4; i++)
            {
                SerialAxis axis = (SerialAxis)i;
                string key = SerialPrefKey(axis);
                float defaultCenter = axis == SerialAxis.Throttle ? 0.5f : 0f;
                float defaultMin = axis == SerialAxis.Throttle ? 0f : -1f;
                serialCalibration[i] = new SerialCalibration
                {
                    center = PlayerPrefs.GetFloat(key + ".center", defaultCenter),
                    min = PlayerPrefs.GetFloat(key + ".min", defaultMin),
                    max = PlayerPrefs.GetFloat(key + ".max", 1f),
                    seenMin = PlayerPrefs.GetFloat(key + ".seenMin", defaultCenter),
                    seenMax = PlayerPrefs.GetFloat(key + ".seenMax", defaultCenter)
                };
                if (PlayerPrefs.GetInt(key + ".guided", 0) == 0 && serialCalibration[i].max - serialCalibration[i].min <
                    (axis == SerialAxis.Throttle ? 1f : 2f) * 0.8f)
                {
                    serialCalibration[i].min = defaultMin;
                    serialCalibration[i].max = 1f;
                }
            }
        }

        private void SampleSerial()
        {
            if (settings == null || !settings.serialEnabled || serial == null || !serial.Connected) return;
            for (int i = 0; i < 4; i++)
            {
                float raw = SerialRawValue((SerialAxis)i);
                serialRaw[i] = raw;
                SerialCalibration calibration = serialCalibration[i];
                if (raw < calibration.seenMin) { calibration.seenMin = raw; calibrationDirty = true; }
                if (raw > calibration.seenMax) { calibration.seenMax = raw; calibrationDirty = true; }
                if (Mathf.Abs(raw - calibration.center) > (i == (int)SerialAxis.Throttle ? 0.02f : 0.04f)) calibration.hasMoved = true;
                serialCalibration[i] = calibration;
            }
            if (calibrationDirty && saveAt <= 0f) saveAt = Time.unscaledTime + 0.75f;
        }

        private float SerialRawValue(SerialAxis axis)
        {
            if (serial == null) return 0f;
            return axis switch
            {
                SerialAxis.Roll => serial.Roll,
                SerialAxis.Pitch => serial.Pitch,
                SerialAxis.Yaw => serial.Yaw,
                SerialAxis.Throttle => serial.Throttle,
                _ => 0f
            };
        }

        private bool TryReadSerialMapping(JoystickAxisMapping mapping, out float value)
        {
            value = 0f;
            if (settings == null || !settings.serialEnabled || serial == null || !serial.Connected) return false;
            int index = (int)mapping.serialAxis;
            SerialCalibration calibration = serialCalibration[index];
            if (!calibration.hasMoved) return false;
            float raw = serialRaw[index];
            float span = raw >= calibration.center ? calibration.max - calibration.center : calibration.center - calibration.min;
            if (span <= 0.0001f) return false;
            float normalized = Mathf.Clamp((raw - calibration.center) / span, -1f, 1f);
            float magnitude = Mathf.Abs(normalized);
            if (magnitude <= mapping.deadZone) return false;
            magnitude = Mathf.InverseLerp(mapping.deadZone, 1f, magnitude);
            float expo = Mathf.Clamp01(mapping.expo);
            magnitude = Mathf.Pow(magnitude, 1f + expo) * Mathf.Min(1f, mapping.sensitivity);
            value = Mathf.Clamp(Mathf.Sign(normalized) * magnitude, -1f, 1f);
            if (mapping.invert) value = -value;
            return Mathf.Abs(value) > 0.0001f;
        }

        private bool IsMappedButtonPressed(JoystickButtonAction action)
        {
            if (settings == null || settings.buttons == null) return false;
            for (int i = 0; i < settings.buttons.Length; i++)
            {
                JoystickButtonMapping mapping = settings.buttons[i];
                if (mapping == null || mapping.action != action || string.IsNullOrEmpty(mapping.controlPath)) continue;
                if (controlsByPath.TryGetValue(mapping.controlPath, out InputControl control) && control is ButtonControl button && button.isPressed)
                    return true;
            }
            return false;
        }

        private void HandleDeviceChange(InputDevice changed, InputDeviceChange change)
        {
            if (changed == device || change == InputDeviceChange.Added || change == InputDeviceChange.Removed ||
                change == InputDeviceChange.Disconnected || change == InputDeviceChange.Reconnected)
            {
                needsDeviceRefresh = true;
                RefreshDevice();
            }
        }

        private void RefreshDeviceIfNeeded()
        {
            if (needsDeviceRefresh || (device != null && !device.added))
            {
                RefreshDevice();
            }
            if (device == null) return;
            bool found = false;
            foreach (InputDevice candidate in InputSystem.devices)
                if (candidate == device) { found = true; break; }
            if (!found) RefreshDevice();
        }

        private void RefreshDevice()
        {
            needsDeviceRefresh = false;
            pointerFallbackConfigured = false;
            device = null;
            allControls.Clear();
            axes.Clear();
            axesByPath.Clear();
            controlsByPath.Clear();
            Array.Clear(buttonPressed, 0, buttonPressed.Length);
            Array.Clear(buttonDown, 0, buttonDown.Length);
            Array.Clear(buttonLast, 0, buttonLast.Length);

            InputDevice bestCandidate = null;
            int bestScore = -1;
            foreach (InputDevice candidate in InputSystem.devices)
            {
                if (candidate is Keyboard || candidate is Mouse) continue;
                bool supported = candidate is Joystick || candidate is Gamepad ||
                    string.Equals(candidate.description.interfaceName, "HID", StringComparison.OrdinalIgnoreCase);
                if (!supported) continue;
                int score = 0;
                for (int i = 0; i < candidate.allControls.Count; i++)
                    if (candidate.allControls[i] is AxisControl && !(candidate.allControls[i] is ButtonControl)) score++;
                if (score > bestScore) { bestCandidate = candidate; bestScore = score; }
            }
            if (bestCandidate == null) return;

            device = bestCandidate;
            LoadSavedBindings();
            for (int i = 0; i < device.allControls.Count; i++)
            {
                InputControl control = device.allControls[i];
                allControls.Add(control);
                controlsByPath[control.path] = control;
                if (!(control is AxisControl axisControl) || control is ButtonControl) continue;
                AxisCalibration axis = new AxisCalibration
                {
                    control = axisControl,
                    path = control.path,
                    prefKey = CalibrationPrefKey(control.path),
                    previous = axisControl.ReadValue(),
                    motionAnchor = axisControl.ReadValue()
                };
                InitializeCalibration(axis, false);
                axes.Add(axis);
                axesByPath[axis.path] = axis;
            }

            RebuildAxisMap();
            ConfigurePointerFallback();
            PlayerPrefs.Save();
            debugRefreshAt = 0f;
        }

        private void InitializeCalibration(AxisCalibration axis, bool reset)
        {
            float raw = axis.control.ReadValue();
            if (!reset && PlayerPrefs.HasKey(axis.prefKey + ".center"))
            {
                axis.center = PlayerPrefs.GetFloat(axis.prefKey + ".center");
                axis.min = PlayerPrefs.GetFloat(axis.prefKey + ".min", raw);
                axis.max = PlayerPrefs.GetFloat(axis.prefKey + ".max", raw);
                axis.seenMin = PlayerPrefs.GetFloat(axis.prefKey + ".seenMin", raw);
                axis.seenMax = PlayerPrefs.GetFloat(axis.prefKey + ".seenMax", raw);
                // Reject stale auto-calibration that captured only the plateau portion of an axis.
                // Explicit guided calibration can still intentionally establish asymmetric ranges.
                InferInitialRange(axis.control, raw, out float expectedMin, out float expectedMax);
                float expectedSpan = Mathf.Max(0.0001f, expectedMax - expectedMin);
                bool explicitlyGuided = PlayerPrefs.GetInt(axis.prefKey + ".guided", 0) != 0;
                if (!explicitlyGuided && axis.max - axis.min < expectedSpan * 0.8f)
                {
                    axis.min = expectedMin;
                    axis.max = expectedMax;
                }
            }
            else
            {
                axis.center = raw;
                axis.seenMin = raw;
                axis.seenMax = raw;
                if (!TryGetConfiguredRange(axis.path, raw, out axis.min, out axis.max))
                    InferInitialRange(axis.control, raw, out axis.min, out axis.max);
            }
            axis.previous = raw;
            axis.motionAnchor = raw;
            axis.hasMoved = false;
            PlayerPrefs.SetFloat(axis.prefKey + ".center", axis.center);
            PlayerPrefs.SetFloat(axis.prefKey + ".min", axis.min);
            PlayerPrefs.SetFloat(axis.prefKey + ".max", axis.max);
            PlayerPrefs.SetFloat(axis.prefKey + ".seenMin", axis.seenMin);
            PlayerPrefs.SetFloat(axis.prefKey + ".seenMax", axis.seenMax);
            SyncMappingCalibration(axis);
        }

        private bool TryGetConfiguredRange(string path, float raw, out float min, out float max)
        {
            for (int i = 0; i < Enum.GetValues(typeof(FlightAxisAction)).Length; i++)
            {
                JoystickAxisMapping mapping = GetMapping((FlightAxisAction)i);
                if (mapping == null || mapping.controlPath != path || !mapping.calibrated || mapping.max <= mapping.min) continue;
                if (raw < mapping.min - 0.001f || raw > mapping.max + 0.001f) continue;
                min = mapping.min;
                max = mapping.max;
                return true;
            }
            min = max = raw;
            return false;
        }

        private static void InferInitialRange(AxisControl control, float raw, out float min, out float max)
        {
            if (control.normalize)
            {
                if (Mathf.Abs(control.normalizeZero - control.normalizeMin) < 0.0001f)
                {
                    min = 0f;
                    max = 1f;
                }
                else if (Mathf.Abs(control.normalizeZero - control.normalizeMax) < 0.0001f)
                {
                    min = -1f;
                    max = 0f;
                }
                else
                {
                    min = -1f;
                    max = 1f;
                }
                return;
            }

            FourCC format = control.stateBlock.format;
            if (format == InputStateBlock.FormatByte) { min = 0f; max = byte.MaxValue; return; }
            if (format == InputStateBlock.FormatSByte) { min = sbyte.MinValue; max = sbyte.MaxValue; return; }
            if (format == InputStateBlock.FormatUShort || format == InputStateBlock.FormatUInt) { min = 0f; max = 1023f; return; }
            if (format == InputStateBlock.FormatShort || format == InputStateBlock.FormatInt) { min = -1023f; max = 1023f; return; }

            if (raw > 0f && raw <= 1.1f)
            {
                min = 0f;
                max = 1f;
            }
            else if (raw >= -1.1f && raw <= 0f)
            {
                min = -1f;
                max = 1f;
            }
            else if (raw >= 0f && raw <= 1023f)
            {
                min = 0f;
                max = 1023f;
            }
            else if (raw < 0f && raw >= -32768f)
            {
                min = -1023f;
                max = 1023f;
            }
            else
            {
                float extent = Mathf.Max(1f, Mathf.Abs(raw) * 2f);
                min = raw >= 0f ? 0f : -extent;
                max = raw >= 0f ? extent : extent;
            }
        }

        private void SyncMappingCalibration(AxisCalibration axis)
        {
            if (settings == null) return;
            for (int i = 0; i < Enum.GetValues(typeof(FlightAxisAction)).Length; i++)
            {
                JoystickAxisMapping mapping = GetMapping((FlightAxisAction)i);
                if (mapping == null || mapping.controlPath != axis.path) continue;
                mapping.center = axis.center;
                mapping.min = axis.min;
                mapping.max = axis.max;
                mapping.calibrated = true;
            }
        }

        private void LoadSavedBindings()
        {
            if (settings == null) return;
            for (int i = 0; i < Enum.GetValues(typeof(FlightAxisAction)).Length; i++)
            {
                FlightAxisAction action = (FlightAxisAction)i;
                JoystickAxisMapping mapping = GetMapping(action);
                if (mapping == null) continue;
                string pathKey = BindingPrefKey(action, "path");
                if (PlayerPrefs.HasKey(pathKey)) mapping.controlPath = PlayerPrefs.GetString(pathKey);
                string invertKey = BindingPrefKey(action, "invert");
                if (PlayerPrefs.HasKey(invertKey)) mapping.invert = PlayerPrefs.GetInt(invertKey) != 0;
            }
        }

        private void RebuildAxisMap()
        {
            if (settings == null) return;
            for (int i = 0; i < axes.Count; i++) SyncMappingCalibration(axes[i]);
        }

        private void ConfigurePointerFallback()
        {
            if (pointerFallbackConfigured || settings == null || axes.Count < 2) return;
            if (!string.IsNullOrEmpty(settings.pointerX.controlPath) || !string.IsNullOrEmpty(settings.pointerY.controlPath))
            {
                pointerFallbackConfigured = true;
                return;
            }

            int x = -1;
            int y = -1;
            if (settings.pointerStick == PointerStickPreference.SecondThumbStickOrHat)
            {
                for (int i = 0; i < axes.Count; i++)
                {
                    string path = axes[i].path.ToLowerInvariant();
                    bool secondary = path.Contains("rightstick") || path.Contains("stick2") ||
                                     path.Contains("thumb2") || path.Contains("second") || path.Contains("hat");
                    if (!secondary) continue;
                    if (x < 0 && (path.Contains("x") || path.EndsWith("horizontal"))) x = i;
                    if (y < 0 && (path.Contains("y") || path.EndsWith("vertical"))) y = i;
                }
                if (x < 0 || y < 0)
                {
                    x = axes.Count >= 4 ? 2 : -1;
                    y = axes.Count >= 4 ? 3 : -1;
                }
            }
            if (x < 0 || y < 0)
            {
                x = 0;
                y = 1;
            }

            settings.pointerX.controlPath = axes[x].path;
            settings.pointerY.controlPath = axes[y].path;
            settings.pointerX.center = axes[x].center;
            settings.pointerX.min = axes[x].min;
            settings.pointerX.max = axes[x].max;
            settings.pointerX.calibrated = true;
            settings.pointerY.center = axes[y].center;
            settings.pointerY.min = axes[y].min;
            settings.pointerY.max = axes[y].max;
            settings.pointerY.calibrated = true;
            pointerFallbackConfigured = true;
        }

        private void SaveBinding(FlightAxisAction action, JoystickAxisMapping mapping)
        {
            PlayerPrefs.SetString(BindingPrefKey(action, "path"), mapping.controlPath ?? string.Empty);
            PlayerPrefs.SetInt(BindingPrefKey(action, "invert"), mapping.invert ? 1 : 0);
            PlayerPrefs.Save();
        }

        private static JoystickAxisMapping GetMapping(FlightAxisAction action, JoystickFlightInputData data = null)
        {
            return data == null ? null : action switch
            {
                FlightAxisAction.Pitch => data.pitch,
                FlightAxisAction.Roll => data.roll,
                FlightAxisAction.Yaw => data.yaw,
                FlightAxisAction.Throttle => data.throttle,
                FlightAxisAction.PointerX => data.pointerX,
                FlightAxisAction.PointerY => data.pointerY,
                _ => null
            };
        }

        private JoystickAxisMapping GetMapping(FlightAxisAction action) => GetMapping(action, settings);
        private string BindingPrefKey(FlightAxisAction action, string field) => PrefPrefix + DeviceIdentity + ".binding." + action + "." + field;
        private string CalibrationPrefKey(string path) => PrefPrefix + DeviceIdentity + ".axis." + path;
        private string SerialPrefKey(SerialAxis axis) => PrefPrefix + "Serial." + axis;
        private string DeviceIdentity => device != null
            ? device.layout + "." + device.description.manufacturer + "." + device.description.product
            : "NoDevice";

        private void SaveCalibration()
        {
            for (int i = 0; i < axes.Count; i++)
            {
                AxisCalibration axis = axes[i];
                PlayerPrefs.SetFloat(axis.prefKey + ".center", axis.center);
                PlayerPrefs.SetFloat(axis.prefKey + ".min", axis.min);
                PlayerPrefs.SetFloat(axis.prefKey + ".max", axis.max);
                PlayerPrefs.SetFloat(axis.prefKey + ".seenMin", axis.seenMin);
                PlayerPrefs.SetFloat(axis.prefKey + ".seenMax", axis.seenMax);
                SyncMappingCalibration(axis);
            }
            for (int i = 0; i < 4; i++)
            {
                SerialAxis axis = (SerialAxis)i;
                SerialCalibration calibration = serialCalibration[i];
                string key = SerialPrefKey(axis);
                PlayerPrefs.SetFloat(key + ".center", calibration.center);
                PlayerPrefs.SetFloat(key + ".min", calibration.min);
                PlayerPrefs.SetFloat(key + ".max", calibration.max);
                PlayerPrefs.SetFloat(key + ".seenMin", calibration.seenMin);
                PlayerPrefs.SetFloat(key + ".seenMax", calibration.seenMax);
                SyncSerialMapping(axis, calibration);
            }
            PlayerPrefs.Save();
            calibrationDirty = false;
            saveAt = Time.unscaledTime + 0.75f;
        }

        private void SyncSerialMapping(SerialAxis axis, SerialCalibration calibration)
        {
            if (settings == null) return;
            for (int i = 0; i < Enum.GetValues(typeof(FlightAxisAction)).Length; i++)
            {
                JoystickAxisMapping mapping = GetMapping((FlightAxisAction)i);
                if (mapping == null || !mapping.useSerial || mapping.serialAxis != axis) continue;
                mapping.center = calibration.center;
                mapping.min = calibration.min;
                mapping.max = calibration.max;
                mapping.calibrated = true;
            }
        }

        private void BuildDebugText()
        {
            debugBuilder.Clear();
            debugBuilder.Append("INPUT DEVICE: ").AppendLine(DetectedDeviceName);
            debugBuilder.Append("SERIAL: ").Append(SerialConnected ? "CONNECTED" : "DISCONNECTED")
                .Append(" port=").Append(SerialPort).Append(" baud=").AppendLine(SerialBaud.ToString());
            debugBuilder.Append("SERIAL RAW: ").AppendLine(SerialLastRawLine);
            debugBuilder.Append("SERIAL AXES R/P/Y/T: ")
                .Append(serialRaw[0].ToString("0.000")).Append(" / ")
                .Append(serialRaw[1].ToString("0.000")).Append(" / ")
                .Append(serialRaw[2].ToString("0.000")).Append(" / ")
                .AppendLine(serialRaw[3].ToString("0.000"));
            debugBuilder.Append("SERIAL BUTTON: ").AppendLine(serial != null && serial.Button ? "ON" : "off");
            Keyboard keyboard = Keyboard.current;
            debugBuilder.Append("KEYBOARD P/R/Y/T: ")
                .Append(keyboard != null ? ((keyboard.sKey.isPressed ? -1f : 0f) + (keyboard.wKey.isPressed ? 1f : 0f)).ToString("0.00") : "0.00")
                .Append(" / ").Append(keyboard != null ? ((keyboard.aKey.isPressed ? -1f : 0f) + (keyboard.dKey.isPressed ? 1f : 0f)).ToString("0.00") : "0.00")
                .Append(" / ").Append(keyboard != null ? ((keyboard.qKey.isPressed ? -1f : 0f) + (keyboard.eKey.isPressed ? 1f : 0f)).ToString("0.00") : "0.00")
                .Append(" / ").Append(keyboard != null ? ((keyboard.leftCtrlKey.isPressed ? -1f : 0f) + (keyboard.leftShiftKey.isPressed ? 1f : 0f)).ToString("0.00") : "0.00");
            debugBuilder.Append("\nMOUSE DELTA: ").Append(Mouse.current != null ? Mouse.current.delta.ReadValue().ToString() : "(none)").AppendLine();
            for (int i = 0; i < allControls.Count; i++)
            {
                TryGetControlRawValue(i, out string raw);
                debugBuilder.Append(GetControlPath(i)).Append(" | ")
                    .Append(GetControlDisplayName(i)).Append(" | ").AppendLine(raw);
            }
            debugText = debugBuilder.ToString();
        }

        private void OnGUI()
        {
            if (!showDebugPanel) return;
            float width = Mathf.Min(1120f, Screen.width - 24f);
            float height = Mathf.Min(640f, Screen.height - 24f);
            Rect view = new Rect(12f, 12f, width, height);
            GUI.Box(view, "");
            debugScroll = GUI.BeginScrollView(new Rect(20f, 20f, width - 16f, height - 16f), debugScroll,
                new Rect(0f, 0f, Mathf.Max(width - 40f, 2400f), 28f + (allControls.Count + 7) * 20f));
            GUI.Label(new Rect(4f, 0f, Mathf.Max(width - 48f, 2380f), 24f + (allControls.Count + 7) * 20f), debugText);
            GUI.EndScrollView();
        }
    }
}
