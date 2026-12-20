using System;
using System.Collections;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace MarinersHUD
{
    internal class EnvironmentSampler
    {
        // v2: full traditional 32-point compass rose (11.25 degrees per point), used for
        // both Heading and Wind.
        private static readonly string[] CompassPoints = new string[] {
            "N","NbE","NNE","NEbN","NE","NEbE","ENE","EbN",
            "E","EbS","ESE","SEbE","SE","SEbS","SSE","SbE",
            "S","SbW","SSW","SWbS","SW","SWbW","WSW","WbS",
            "W","WbN","WNW","NWbW","NW","NWbN","NNW","NbW" };

        private readonly HudConfig _config;
        private readonly TelemetrySnapshot _snap;
        private readonly ManualLogSource _logger;
        private readonly AccessTools.FieldRef<WeatherStorms, float> _cloudyBorderRef;
        private readonly AccessTools.FieldRef<WeatherStorms, float> _rainBorderRef;

        private float _stormProximity = 1f;    // smoothed 0=in storm .. 1=clear
        private bool _stormProximityInit;
        private float _conditionHoldTimer;

        private float _pressureTrendRef;
        private float _pressureTrendTimer;
        private bool _pressureTrendInit;

        // v2 reflection caches
        private Type _sunType;
        private FieldInfo _sunGlobalTimeField;
        private FieldInfo _sunLocalTimeField;
        private UnityEngine.Object _sunObj;
        private Type _fomType;
        private FieldInfo _fomInstanceField;
        private PropertyInfo _fomInstanceProp;
        private MethodInfo _fomGetGlobeCoords;
        private MethodInfo _climGetPressureMb;
        private MethodInfo _climGetTempC;
        private MethodInfo _climGetTempF;
        private MethodInfo _climGetHumidity;
        private bool _climateAttempted;
        private bool _climateResolved;
        private string _climateUnit; // discovered unit ("C"/"F"), null until known
        private bool _fomCoordsTakesTransform;  // game API: GetGlobeCoords(Transform)
        private object _lastCoordsRaw;          // boxed Vector3 from GetGlobeCoords (fed to Climate)
        private bool _climPressureNeedsCoords;
        private bool _climTempCNeedsCoords;
        private bool _climTempFNeedsCoords;
        private bool _climHumidityNeedsCoords;
        private MethodInfo _fogIsRunningGetter; // RandomEncounters.DenseFog.IsRunning
        private bool _fogAttempted;
        private bool _fogResolved;

        internal EnvironmentSampler(
            HudConfig config,
            TelemetrySnapshot snap,
            ManualLogSource logger,
            AccessTools.FieldRef<WeatherStorms, float> cloudyBorderRef,
            AccessTools.FieldRef<WeatherStorms, float> rainBorderRef)
        {
            _config = config;
            _snap = snap;
            _logger = logger;
            _cloudyBorderRef = cloudyBorderRef;
            _rainBorderRef = rainBorderRef;
        }

        // ==================================================================================
        // v2: reflection bridges. All NEW game APIs (Sun, FloatingOriginManager) and all
        // cross-mod APIs (Climate, RandomEncounters) are reached via reflection so the DLL
        // loads cleanly even when those mods are absent.
        // ==================================================================================
        internal void InitReflection()
        {
            _sunType = AccessTools.TypeByName("Sun");
            if (_sunType != null)
            {
                _sunGlobalTimeField = AccessTools.Field(_sunType, "globalTime");
                _sunLocalTimeField = AccessTools.Field(_sunType, "localTime");
            }
            _fomType = AccessTools.TypeByName("FloatingOriginManager");
            if (_fomType != null)
            {
                _fomInstanceField = AccessTools.Field(_fomType, "instance");
                if (_fomInstanceField == null)
                    _fomInstanceProp = AccessTools.Property(_fomType, "instance");
                _fomGetGlobeCoords = AccessTools.Method(_fomType, "GetGlobeCoords");
                if (_fomGetGlobeCoords != null)
                    _fomCoordsTakesTransform = _fomGetGlobeCoords.GetParameters().Length >= 1;
            }
        }

        internal static string CompassPoint(float degrees)
        {
            degrees = degrees % 360f;
            if (degrees < 0f) degrees += 360f;
            int index = (int)Mathf.Round(degrees / 11.25f) % 32;
            return CompassPoints[index];
        }

        // Full Beaufort scale, thresholds and names matching SailInfo's own readout.
        internal static string WindWord(float knots)
        {
            if (knots < 1f) return "Calm (0)";
            if (knots < 3f) return "Light Air (1)";
            if (knots < 6f) return "Light Breeze (2)";
            if (knots < 10f) return "Gentle Breeze (3)";
            if (knots < 16f) return "Moderate Breeze (4)";
            if (knots < 21f) return "Fresh Breeze (5)";
            if (knots < 27f) return "Strong Breeze (6)";
            if (knots < 33f) return "High Wind (7)";
            if (knots < 40f) return "Gale (8)";
            if (knots < 47f) return "Strong Gale (9)";
            if (knots < 55f) return "Storm (10)";
            if (knots < 63f) return "Violent Storm (11)";
            return "Hurricane-force (12)";
        }

        // Climate barometer-card wording.
        internal static string PressureWord(float mb)
        {
            if (mb < 965f) return "Stormy";
            if (mb < 990f) return "Rain";
            if (mb < 1015f) return "Change";
            if (mb < 1040f) return "Fair";
            return "Very Dry";
        }

        internal void UpdateConditions()
        {
            float cloudyBorder = 0.4f;
            float rainBorder = 0.1f;
            float proximityRaw = 1f;
            WeatherStorms storms = WeatherStorms.instance;
            if (storms != null)
            {
                if (_cloudyBorderRef != null) cloudyBorder = _cloudyBorderRef(storms);
                if (_rainBorderRef != null) rainBorder = _rainBorderRef(storms);
                proximityRaw = WeatherStorms.currentStormDistance;
            }

            if (!_stormProximityInit)
            {
                _stormProximity = proximityRaw;
                _stormProximityInit = true;
            }
            else
            {
                _stormProximity = Mathf.Lerp(_stormProximity, proximityRaw, Time.deltaTime * 0.6f);
            }

            float squallyBorder = (cloudyBorder + rainBorder) * 0.5f;
            const float margin = 0.04f;
            int target;
            float p = _stormProximity;
            if (p >= cloudyBorder + margin) target = 0;
            else if (p >= squallyBorder + margin) target = 1;
            else if (p >= rainBorder + margin) target = 2;
            else target = 3;

            if (Mathf.Abs(p - cloudyBorder) < margin ||
                Mathf.Abs(p - squallyBorder) < margin ||
                Mathf.Abs(p - rainBorder) < margin)
            {
                target = _snap.ConditionSeverity;
            }

            if (target != _snap.ConditionSeverity)
            {
                _conditionHoldTimer += Time.deltaTime;
                if (_conditionHoldTimer >= 2f)
                {
                    _snap.ConditionSeverity = target;
                    _conditionHoldTimer = 0f;
                }
            }
            else
            {
                _conditionHoldTimer = 0f;
            }
        }

        private void ResolveClimateOnce()
        {
            if (_climateAttempted) return;
            _climateAttempted = true;

            if (!Chainloader.PluginInfos.ContainsKey("com.raddude.climate")) return;

            Type service = AccessTools.TypeByName("Climate.API.WeatherService");
            if (service == null)
                service = AccessTools.TypeByName("Climate.WeatherService");
            if (service == null)
            {
                _logger.LogWarning("[" + MarinersHUDPlugin.PluginInfo.Name + "] Climate plugin found, but WeatherService type could not be resolved.");
                return;
            }

            bool needsCoords;
            _climGetPressureMb = FindClimateMethod(service,
                new string[] { "GetCurrentPressureMb", "GetPressureMb" }, out needsCoords);
            _climPressureNeedsCoords = needsCoords;
            _climGetTempC = FindClimateMethod(service,
                new string[] { "GetCurrentTemperatureC", "GetTemperatureC" }, out needsCoords);
            _climTempCNeedsCoords = needsCoords;
            _climGetTempF = FindClimateMethod(service,
                new string[] { "GetCurrentTemperatureF", "GetTemperatureF" }, out needsCoords);
            _climTempFNeedsCoords = needsCoords;
            _climGetHumidity = FindClimateMethod(service,
                new string[] { "GetRelativeHumidity" }, out needsCoords);
            _climHumidityNeedsCoords = needsCoords;
            _climateResolved = (_climGetPressureMb != null || _climGetTempC != null || _climGetHumidity != null);
            if (_climateResolved)
                _logger.LogInfo("[" + MarinersHUDPlugin.PluginInfo.Name + "] Climate mod detected - barometer/thermometer/hygrometer readings enabled.");
        }

        private static MethodInfo FindClimateMethod(Type service, string[] names, out bool needsCoords)
        {
            needsCoords = false;
            MethodInfo[] all;
            try { all = service.GetMethods(BindingFlags.Public | BindingFlags.Static); }
            catch (Exception) { return null; }
            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name != names[n]) continue;
                    ParameterInfo[] ps = all[i].GetParameters();
                    if (ps.Length == 0) { needsCoords = false; return all[i]; }
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(Vector3))
                    { needsCoords = true; return all[i]; }
                }
            }
            return null;
        }

        private float InvokeClimateFloat(MethodInfo method, bool needsCoords)
        {
            if (method == null) return float.NaN;
            try
            {
                object result;
                if (needsCoords)
                {
                    if (_lastCoordsRaw == null) return float.NaN;
                    result = method.Invoke(null, new object[] { _lastCoordsRaw });
                }
                else
                {
                    result = method.Invoke(null, null);
                }
                if (result is float) return (float)result;
                if (result is double) return (float)(double)result;
            }
            catch (Exception) { }
            return float.NaN;
        }

        private string DiscoverClimateUnit()
        {
            if (_climateUnit != null) return _climateUnit;
            try
            {
                BepInEx.PluginInfo climateInfo;
                if (!Chainloader.PluginInfos.TryGetValue("com.raddude.climate", out climateInfo)
                    || climateInfo.Instance == null) return null;
                ConfigFile cfg = climateInfo.Instance.Config;
                if (cfg == null) return null;
                MethodInfo getEntries = cfg.GetType().GetMethod("GetConfigEntries");
                if (getEntries == null) return null;
                IEnumerable entries = getEntries.Invoke(cfg, null) as IEnumerable;
                if (entries == null) return null;
                foreach (object entryObj in entries)
                {
                    ConfigEntryBase entry = entryObj as ConfigEntryBase;
                    if (entry == null || entry.Definition == null) continue;
                    string key = entry.Definition.Key ?? string.Empty;
                    if (key.IndexOf("unit", StringComparison.OrdinalIgnoreCase) < 0 &&
                        key.IndexOf("fahrenheit", StringComparison.OrdinalIgnoreCase) < 0 &&
                        key.IndexOf("celsius", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    object boxed = entry.BoxedValue;
                    if (boxed is bool)
                    {
                        bool flag = (bool)boxed;
                        bool keyIsF = key.IndexOf("fahrenheit", StringComparison.OrdinalIgnoreCase) >= 0;
                        _climateUnit = (keyIsF == flag) ? "F" : "C";
                        return _climateUnit;
                    }
                    string text = boxed != null ? boxed.ToString() : string.Empty;
                    if (text.Equals("F", StringComparison.OrdinalIgnoreCase) ||
                        text.IndexOf("fahrenheit", StringComparison.OrdinalIgnoreCase) >= 0)
                    { _climateUnit = "F"; return "F"; }
                    if (text.Equals("C", StringComparison.OrdinalIgnoreCase) ||
                        text.IndexOf("celsius", StringComparison.OrdinalIgnoreCase) >= 0)
                    { _climateUnit = "C"; return "C"; }
                }
            }
            catch (Exception) { }
            return null;
        }

        // v2: pressure / time / temperature / humidity snapshot (1 Hz).
        internal void UpdateEnvironmentReadings()
        {
            ResolveClimateOnce();
            ResolveFogOnce();

            // Refresh the globe coordinates first: Climate >= 1.0.0 derives temperature
            // from latitude, and the debug readout wants the raw values visible.
            if (_climateResolved || _config.DebugReadout.Value)
            {
                float coordLatNow, coordLonNow;
                TryGetLatLonDeg(out coordLatNow, out coordLonNow);
            }

            // --- Pressure (Climate mod) + trend ---
            _snap.PressureValid = false;
            if (_climateResolved)
            {
                float mb = InvokeClimateFloat(_climGetPressureMb, _climPressureNeedsCoords);
                if (!float.IsNaN(mb) && mb > 0f)
                {
                    _snap.PressureMb = mb;
                    _snap.PressureValid = true;
                    if (!_pressureTrendInit)
                    {
                        _pressureTrendRef = mb;
                        _pressureTrendInit = true;
                        _pressureTrendTimer = 30f;
                    }
                    else
                    {
                        _pressureTrendTimer -= 1f;
                        if (_pressureTrendTimer <= 0f)
                        {
                            float delta = mb - _pressureTrendRef;
                            if (delta > 0.2f) _snap.PressureTrend = 1;
                            else if (delta < -0.2f) _snap.PressureTrend = -1;
                            else _snap.PressureTrend = 0;
                            _pressureTrendRef = mb;
                            _pressureTrendTimer = 30f;
                        }
                    }
                }
            }

            // --- Time: locate the Sun once here (1 Hz) ---
            if (_sunType != null && _sunObj == null)
                _sunObj = UnityEngine.Object.FindObjectOfType(_sunType);
            if (_config.DebugReadout.Value && _sunObj != null)
            {
                try
                {
                    float rawG = _sunGlobalTimeField != null ? (float)_sunGlobalTimeField.GetValue(_sunObj) : float.NaN;
                    float rawL = _sunLocalTimeField != null ? (float)_sunLocalTimeField.GetValue(_sunObj) : float.NaN;
                    _snap.DbgSunRaw = "g=" + rawG.ToString("F4") + " l=" + rawL.ToString("F4");
                }
                catch (Exception) { }
            }

            // --- Temperature (Climate mod) ---
            _snap.TempValid = false;
            if (_climateResolved)
            {
                string unit = _config.TemperatureUnit.Value ?? "auto";
                if (unit != "C" && unit != "F")
                {
                    string discovered = DiscoverClimateUnit();
                    unit = discovered != null ? discovered : "C";
                }
                MethodInfo tempMethod = unit == "F" ? _climGetTempF : _climGetTempC;
                bool tempNeedsCoords = unit == "F" ? _climTempFNeedsCoords : _climTempCNeedsCoords;
                float temp = InvokeClimateFloat(tempMethod, tempNeedsCoords);
                if (!float.IsNaN(temp))
                {
                    _snap.TempText = temp.ToString("F0") + "\u00B0" + unit;
                    _snap.TempValid = true;
                }
            }

            // --- Humidity (Climate mod) ---
            _snap.HumidityValid = false;
            if (_climateResolved && _climGetHumidity != null)
            {
                float rh = InvokeClimateFloat(_climGetHumidity, _climHumidityNeedsCoords);
                if (!float.IsNaN(rh) && rh >= 0f)
                {
                    _snap.HumidityText = (Mathf.Clamp01(rh) * 100f).ToString("F0") + "%";
                    _snap.HumidityValid = true;
                }
            }

            // --- Dense fog (Random Encounters mod) ---
            _snap.FogRunning = IsDenseFogRunning();
        }

        internal void UpdateTimeReading()
        {
            _snap.TimeValid = false;
            if (_sunObj == null) return;
            FieldInfo field = _config.PreferLocalTime.Value && _sunLocalTimeField != null
                ? _sunLocalTimeField : _sunGlobalTimeField;
            if (field == null) return;
            try
            {
                float raw = (float)field.GetValue(_sunObj);
                _snap.TimeText = FormatGameTime(raw);
                _snap.TimeValid = true;
            }
            catch (Exception) { }
        }

        private static string FormatGameTime(float raw)
        {
            float hours = raw % 24f;
            if (hours < 0f) hours += 24f;
            int h = (int)hours;
            int m = (int)((hours - h) * 60f);
            if (m >= 60) { m = 0; h = (h + 1) % 24; }
            if (h >= 24) h -= 24;
            return h.ToString("00") + ":" + m.ToString("00");
        }

        private bool TryGetLocalHours(out float hours)
        {
            hours = 0f;
            if (_sunType == null || _sunObj == null) return false;
            FieldInfo field = _sunLocalTimeField != null ? _sunLocalTimeField : _sunGlobalTimeField;
            if (field == null) return false;
            try
            {
                float raw = (float)field.GetValue(_sunObj);
                hours = raw % 24f;
                if (hours < 0f) hours += 24f;
                return true;
            }
            catch (Exception) { return false; }
        }

        private bool TryGetLatLonDeg(out float latDeg, out float lonDeg)
        {
            latDeg = 0f;
            lonDeg = 0f;
            if (_fomGetGlobeCoords == null) return false;
            object target = null;
            if (!_fomGetGlobeCoords.IsStatic)
            {
                try
                {
                    if (_fomInstanceField != null) target = _fomInstanceField.GetValue(null);
                    else if (_fomInstanceProp != null) target = _fomInstanceProp.GetValue(null, null);
                }
                catch (Exception) { }
                if (target == null) return false;
            }
            object[] invokeArgs = null;
            if (_fomCoordsTakesTransform)
            {
                Transform boat = GameState.lastBoat;
                if (boat == null) return false;
                invokeArgs = new object[] { boat };
            }
            object result;
            try { result = _fomGetGlobeCoords.Invoke(target, invokeArgs); }
            catch (Exception) { return false; }
            if (result == null) return false;
            _lastCoordsRaw = result;

            float x = 0f, y = 0f, z = 0f;
            bool gotVector = false;
            if (result is Vector2)
            {
                Vector2 v = (Vector2)result;
                x = v.x; y = v.y; gotVector = true;
            }
            else if (result is Vector3)
            {
                Vector3 v = (Vector3)result;
                x = v.x; y = v.y; z = v.z; gotVector = true;
            }
            else
            {
                Type rt = result.GetType();
                FieldInfo fx = rt.GetField("x");
                FieldInfo fy = rt.GetField("y");
                FieldInfo fz = rt.GetField("z");
                if (fx != null && fy != null)
                {
                    x = Convert.ToSingle(fx.GetValue(result));
                    y = Convert.ToSingle(fy.GetValue(result));
                    if (fz != null) z = Convert.ToSingle(fz.GetValue(result));
                    gotVector = true;
                }
            }
            if (!gotVector) return false;

            if (_config.DebugReadout.Value)
                _snap.DbgCoordsRaw = "x=" + x.ToString("F4") + " y=" + y.ToString("F4") + " z=" + z.ToString("F4");

            float scale = _config.CoordUnitsPerDegree.Value;
            if (scale == 0f) scale = 1f;
            latDeg = PickAxis(_config.CoordLatAxis.Value, x, y, z) / scale;
            lonDeg = PickAxis(_config.CoordLonAxis.Value, x, y, z) / scale;
            if (_config.CoordFlipLat.Value) latDeg = -latDeg;
            if (_config.CoordFlipLon.Value) lonDeg = -lonDeg;
            return true;
        }

        private static float PickAxis(string axis, float x, float y, float z)
        {
            if (axis == null) return y;
            string a = axis.Trim().ToLowerInvariant();
            if (a == "x") return x;
            if (a == "z") return z;
            return y;
        }

        internal void UpdateNavigation()
        {
            _snap.NavLatFresh = false;
            _snap.NavLonFresh = false;
            if (!_snap.HasQuadrant && !_snap.HasChronoCompass && !_snap.HasSextant) return;
            if (_snap.ConditionSeverity != 0) return;
            if (_config.FogBlocksSights.Value && _snap.FogRunning) return;

            float hours;
            if (!TryGetLocalHours(out hours)) return;
            float latRaw, lonRaw;
            if (!TryGetLatLonDeg(out latRaw, out lonRaw)) return;

            bool latFix = false;
            bool lonFix = false;

            if (_snap.HasSextant)
            {
                if (InWindows(hours, _config.SextantTwilightWindows.Value))
                {
                    latFix = true; lonFix = true;
                }
                else if (InWindows(hours, _config.SextantNoonWindow.Value))
                {
                    latFix = true;
                }
                else if (InWindows(hours, _config.SextantTimeSightWindows.Value))
                {
                    if (_snap.HasChronometer) lonFix = true;
                }
                else if (InWindows(hours, _config.SextantPolarisWindow.Value))
                {
                    if (!_config.PolarisNorthOnly.Value || latRaw >= 0f) latFix = true;
                }
            }
            if (_snap.HasChronoCompass && InWindows(hours, _config.ChronoCompassWindow.Value))
            {
                latFix = true; lonFix = true;
            }
            if (_snap.HasQuadrant && InWindows(hours, _config.QuadrantWindow.Value))
            {
                latFix = true;
            }

            if (latFix)
            {
                _snap.NavLatDeg = latRaw;
                _snap.NavLatEverFixed = true;
                _snap.NavLatFresh = true;
                if (_snap.TimeValid) _snap.NavLatFixTimeText = _snap.TimeText;
            }
            if (lonFix)
            {
                _snap.NavLonDeg = lonRaw;
                _snap.NavLonEverFixed = true;
                _snap.NavLonFresh = true;
                if (_snap.TimeValid) _snap.NavLonFixTimeText = _snap.TimeText;
            }
        }

        private static bool InWindows(float hours, string spec)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            foreach (string part in spec.Split(new char[] { ',' }))
            {
                string w = part.Trim();
                if (w.Length == 0) continue;
                int dash = w.IndexOf('-');
                if (dash <= 0 || dash >= w.Length - 1) continue;
                float start, end;
                if (!TryParseHours(w.Substring(0, dash), out start)) continue;
                if (!TryParseHours(w.Substring(dash + 1), out end)) continue;
                if (start <= end)
                {
                    if (hours >= start && hours <= end) return true;
                }
                else
                {
                    if (hours >= start || hours <= end) return true;
                }
            }
            return false;
        }

        private static bool TryParseHours(string s, out float hours)
        {
            hours = 0f;
            if (s == null) return false;
            s = s.Trim();
            int colon = s.IndexOf(':');
            if (colon > 0)
            {
                int h, m;
                if (!int.TryParse(s.Substring(0, colon), out h)) return false;
                if (!int.TryParse(s.Substring(colon + 1), out m)) return false;
                hours = h + m / 60f;
                return true;
            }
            float f;
            if (!float.TryParse(s, out f)) return false;
            hours = f;
            return true;
        }

        private void ResolveFogOnce()
        {
            if (_fogAttempted) return;
            _fogAttempted = true;

            Type fogType = AccessTools.TypeByName("RandomEncounters.DenseFog");
            if (fogType != null)
            {
                _fogIsRunningGetter = AccessTools.Method(fogType, "get_IsRunning");
                if (_fogIsRunningGetter != null && _fogIsRunningGetter.IsStatic)
                {
                    _fogResolved = true;
                    _logger.LogInfo("[" + MarinersHUDPlugin.PluginInfo.Name + "] Random Encounters mod detected - dense fog will block celestial sights.");
                }
            }
        }

        private bool IsDenseFogRunning()
        {
            if (!_fogResolved) return false;
            try
            {
                object result = _fogIsRunningGetter.Invoke(null, null);
                return (result is bool) && (bool)result;
            }
            catch (Exception) { return false; }
        }
    }
}