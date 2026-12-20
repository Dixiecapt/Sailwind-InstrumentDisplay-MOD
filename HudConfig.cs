using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace MarinersHUD
{
    internal class HudConfig
    {
        // --- Config: weight profiles ---
        internal ConfigEntry<float> FbLight;
        internal ConfigEntry<float> FbTrim;
        internal ConfigEntry<float> FbLaden;
        internal ConfigEntry<float> FbWeatherly;
        internal ConfigEntry<float> FbDeep;
        internal ConfigEntry<float> FbOverburdened;
        internal ConfigEntry<string> BurdenMode;
        internal ConfigEntry<float> TenderBelowGMBeam;
        internal ConfigEntry<float> DangerBelowGMBeam;
        internal ConfigEntry<bool> ListFloodWarn;
        internal ConfigEntry<float> ListOverloadedFraction;
        internal ConfigEntry<float> ListLoadedFraction;
        internal ConfigEntry<bool> BilgeFloodWarn;
        internal ConfigEntry<float> BilgeFloodPct;
        internal ConfigEntry<float> BurdenDebounce;
        internal ConfigEntry<bool> DebugReadout;

        // --- Config: HUD sections ---
        internal ConfigEntry<bool> HudVisible;
        internal ConfigEntry<bool> ShowInstruments;
        internal ConfigEntry<bool> ShowCargo;
        internal ConfigEntry<bool> ShowSounding;
        internal ConfigEntry<bool> ShowStatus;
        internal ConfigEntry<bool> ShowWeather;
        internal ConfigEntry<KeyCode> HudToggleKey;
        internal ConfigEntry<KeyCode> InstrumentsToggleKey;
        internal ConfigEntry<KeyCode> CargoToggleKey;
        internal ConfigEntry<KeyCode> SoundingToggleKey;
        internal ConfigEntry<KeyCode> StatusToggleKey;
        internal ConfigEntry<KeyCode> WeatherToggleKey;

        // --- Config: HUD position & lock ---
        internal const float DefaultHudPosX = 20f;
        internal const float DefaultHudPosY = 60f;
        internal ConfigEntry<float> HudPosX;
        internal ConfigEntry<float> HudPosY;
        internal ConfigEntry<bool> HudLocked;
        internal ConfigEntry<bool> ResetWindowPosition;

        // --- Config: appearance ---
        internal ConfigEntry<string> FontName;
        internal ConfigEntry<int> FontSize;
        internal ConfigEntry<float> PanelAlpha;
        internal ConfigEntry<float> TextAlpha;
        internal ConfigEntry<bool> TextShadow;

        // --- Config: equipment requirements ---
        internal ConfigEntry<bool> RequireChipLog;
        internal ConfigEntry<bool> RequireCompass;
        internal ConfigEntry<bool> RequireWindIndicator;
        internal ConfigEntry<string> ChipLogNames;
        internal ConfigEntry<string> CompassNames;
        internal ConfigEntry<string> WindIndicatorNames;

        // --- Config: v2 HUD / equipment gates ---
        internal ConfigEntry<bool> HideWhenAshore;
        internal ConfigEntry<bool> ShowPosition;
        internal ConfigEntry<KeyCode> PositionToggleKey;
        internal ConfigEntry<bool> RequireBarometerForConditions;
        internal ConfigEntry<bool> RequireThermometerForTemperature;
        internal ConfigEntry<bool> RequireHygrometerForHumidity;
        internal ConfigEntry<bool> RequireInclinometerForHeel;
        internal ConfigEntry<bool> RequireChronometerForTime;
        internal ConfigEntry<string> ChronometerNames;
        internal ConfigEntry<string> ChronoCompassNames;
        internal ConfigEntry<string> QuadrantNames;
        internal ConfigEntry<string> SextantNames;
        internal ConfigEntry<string> BarometerNames;
        internal ConfigEntry<string> ThermometerNames;
        internal ConfigEntry<string> HygrometerNames;
        internal ConfigEntry<string> InclinometerNames;

        // --- Pre-parsed equipment token arrays (zero per-call Split/Trim) ---
        internal string[] ChipLogTokens;
        internal string[] CompassTokens;
        internal string[] WindIndicatorTokens;
        internal string[] ChronometerTokens;
        internal string[] ChronoCompassTokens;
        internal string[] QuadrantTokens;
        internal string[] SextantTokens;
        internal string[] BarometerTokens;
        internal string[] ThermometerTokens;
        internal string[] HygrometerTokens;
        internal string[] InclinometerTokens;

        // --- Config: v2 environment ---
        internal ConfigEntry<bool> ShowTime;
        internal ConfigEntry<bool> ShowTemperature;
        internal ConfigEntry<bool> ShowHumidity;
        internal ConfigEntry<bool> PreferLocalTime;
        internal ConfigEntry<string> TemperatureUnit;

        // --- Config: v2 navigation ---
        internal ConfigEntry<string> QuadrantWindow;
        internal ConfigEntry<string> ChronoCompassWindow;
        internal ConfigEntry<string> SextantNoonWindow;
        internal ConfigEntry<string> SextantTimeSightWindows;
        internal ConfigEntry<string> SextantPolarisWindow;
        internal ConfigEntry<string> SextantTwilightWindows;
        internal ConfigEntry<bool> PolarisNorthOnly;
        internal ConfigEntry<string> CoordLatAxis;
        internal ConfigEntry<string> CoordLonAxis;
        internal ConfigEntry<float> CoordUnitsPerDegree;
        internal ConfigEntry<bool> CoordFlipLat;
        internal ConfigEntry<bool> CoordFlipLon;
        internal ConfigEntry<bool> FogBlocksSights;
        internal ConfigEntry<string> CoordFormat;

        internal void Bind(ConfigFile config)
        {
            FbLight = config.Bind("LoadStatusThresholds", "DepthFrac_Light", 0.50f,
                "Weight ladder: at/above this freeboard/hull-depth fraction she reads 'Light' (riding high).");
            FbTrim = config.Bind("LoadStatusThresholds", "DepthFrac_Trim", 0.42f,
                "Weight ladder: at/above this she reads 'Trim' (ideal draft).");
            FbLaden = config.Bind("LoadStatusThresholds", "DepthFrac_Laden", 0.34f,
                "Weight ladder: at/above this she reads 'Laden' (full standard cargo).");
            FbWeatherly = config.Bind("LoadStatusThresholds", "DepthFrac_Weatherly", 0.26f,
                "Weight ladder: at/above this she reads 'Weatherly' (over-laden but still weather-safe).");
            FbDeep = config.Bind("LoadStatusThresholds", "DepthFrac_Deep", 0.17f,
                "Weight ladder: at/above this she reads 'Deep' (yellow - sitting low, mind the weather / bilge).");
            FbOverburdened = config.Bind("LoadStatusThresholds", "DepthFrac_Overburdened", 0.08f,
                "Weight ladder: at/above this she reads 'Overburdened' (red - freeboard critically low). Below it she reads 'Awash' (sea over the deck).");

            BurdenMode = config.Bind("LoadStatusThresholds", "BurdenMode", "stability",
                "'stability' (recommended) combines BOTH axes: how deep she sits (weight) AND how tippy she is (centre of gravity vs beam/draft, plus off-centre list).");
            TenderBelowGMBeam = config.Bind("LoadStatusThresholds", "TenderBelowGMBeam", 0.06f,
                "Stability: below this metacentric-height/beam ratio she is getting top-heavy and reads 'Tender' (yellow).");
            DangerBelowGMBeam = config.Bind("LoadStatusThresholds", "CrankBelowGMBeam", 0.03f,
                "Stability: below this GM/beam ratio she is dangerously top-heavy (near capsize) and reads 'Crank' (red).");

            ListFloodWarn = config.Bind("LoadStatusThresholds", "ListFloodWarning", true,
                "Also judge stability from an OFF-CENTRE load that heels her toward the point where the low rail submerges.");
            ListOverloadedFraction = config.Bind("LoadStatusThresholds", "ListCrankHeelFraction", 0.82f,
                "List: at this fraction of the rail-immersion angle she reads 'Crank' (red - rail nearly under). At/above 1.0 she reads 'Awash'.");
            ListLoadedFraction = config.Bind("LoadStatusThresholds", "ListTenderHeelFraction", 0.60f,
                "List: at this fraction of the rail-immersion angle she reads 'Tender' (yellow - heeling hard).");

            BurdenDebounce = config.Bind("LoadStatusThresholds", "BurdenDebounceSeconds", 1.5f,
                "A change in the Burden word must hold this many seconds before it shows.");

            BilgeFloodWarn = config.Bind("LoadStatusThresholds", "BilgeFloodWarning", true,
                "Geometry-independent safety net: if bilge water is climbing while the hull is undamaged, escalate to Crank/Awash.");
            BilgeFloodPct = config.Bind("LoadStatusThresholds", "BilgeFloodPercent", 1.5f,
                "Bilge safety net: once the bilge is at least this % full AND still rising (with the hull undamaged) she reads Crank; at this + 3.5% she reads Awash.");

            DebugReadout = config.Bind("Debug", "DebugMassReadout", false,
                "Adds raw hull/parts/total mass, boat internal name, stability figures, sounding-ray hit, and logs game font names.");

            HudVisible = config.Bind("HUDSections", "HudVisible", true, "Master switch for the whole HUD.");
            ShowInstruments = config.Bind("HUDSections", "ShowInstruments", true, "Instruments section (Speed / Heading / Heel).");
            ShowCargo = config.Bind("HUDSections", "ShowCargo", true, "Cargo section (Deadweight / Freeboard / Burden).");
            ShowSounding = config.Bind("HUDSections", "ShowSounding", true, "Sounding section (Sea Depth / Keel Clearance).");
            ShowStatus = config.Bind("HUDSections", "ShowStatus", true, "Status section (Hull Integrity / Bilge Water).");
            ShowWeather = config.Bind("HUDSections", "ShowWeather", true, "Weather section (Wind / Conditions).");

            HudToggleKey = config.Bind("HUDSections", "HudToggleKey", KeyCode.F8, "Key that shows/hides the entire HUD. None to disable.");
            InstrumentsToggleKey = config.Bind("HUDSections", "InstrumentsToggleKey", KeyCode.None, "Optional collapse key.");
            CargoToggleKey = config.Bind("HUDSections", "CargoToggleKey", KeyCode.None, "Optional collapse key.");
            SoundingToggleKey = config.Bind("HUDSections", "SoundingToggleKey", KeyCode.None, "Optional collapse key.");
            StatusToggleKey = config.Bind("HUDSections", "StatusToggleKey", KeyCode.None, "Optional collapse key.");
            WeatherToggleKey = config.Bind("HUDSections", "WeatherToggleKey", KeyCode.None, "Optional collapse key.");

            HudPosX = config.Bind("HUDPosition", "HudPosX", DefaultHudPosX,
                "Horizontal screen position of the HUD (pixels from the left edge).");
            HudPosY = config.Bind("HUDPosition", "HudPosY", DefaultHudPosY,
                "Vertical screen position of the HUD (pixels from the top edge).");
            HudLocked = config.Bind("HUDPosition", "HudLocked", true,
                "Lock the HUD in place. Click the small padlock button on the HUD (or set false here) to drag it elsewhere.");
            ResetWindowPosition = config.Bind("HUDPosition", "ResetWindowPosition", false,
                "Toggle on to reset the HUD back to its default top-left position (automatically flips back to false).");

            ResetWindowPosition.SettingChanged += delegate
            {
                if (ResetWindowPosition.Value)
                {
                    HudPosX.Value = DefaultHudPosX;
                    HudPosY.Value = DefaultHudPosY;
                    ResetWindowPosition.Value = false;
                }
            };

            FontName = config.Bind("Appearance", "FontName", "auto", "Font for the HUD.");
            FontSize = config.Bind("Appearance", "FontSize", 13, "HUD text size.");
            PanelAlpha = config.Bind("Appearance", "PanelAlpha", 0.18f, "Opacity of the section background panels.");
            TextAlpha = config.Bind("Appearance", "TextAlpha", 0.95f, "Opacity of the HUD text.");
            TextShadow = config.Bind("Appearance", "TextShadow", true, "Draw a subtle dark drop-shadow behind the text.");

            RequireChipLog = config.Bind("EquipmentRequirements", "RequireChipLogForSpeed", true, "Only show Speed when a chip log is aboard.");
            RequireCompass = config.Bind("EquipmentRequirements", "RequireCompassForHeading", true, "Only show Heading when a compass is aboard.");
            RequireWindIndicator = config.Bind("EquipmentRequirements", "RequireWindIndicatorForWind", true, "Only show Wind when a wind indicator is on the ship.");
            ChipLogNames = config.Bind("EquipmentRequirements", "ChipLogItemNames", "chip log,chiplog", "Comma-separated name fragments identifying a chip log item aboard.");
            CompassNames = config.Bind("EquipmentRequirements", "CompassItemNames", "compass,binnacle", "Comma-separated name fragments identifying a compass item aboard.");
            WindIndicatorNames = config.Bind("EquipmentRequirements", "WindIndicatorNames", "windicator,tell tale,telltale,wind indicator,wind compass,windsock", "Comma-separated name fragments identifying a wind indicator.");

            HideWhenAshore = config.Bind("HUDSections", "HideWhenAshore", true, "Hide the whole HUD while you are not aboard a boat.");
            ShowPosition = config.Bind("HUDSections", "ShowPosition", true, "Position section (Latitude / Longitude from celestial navigation).");
            PositionToggleKey = config.Bind("HUDSections", "PositionToggleKey", KeyCode.None, "Optional collapse key for the Position section.");

            RequireBarometerForConditions = config.Bind("EquipmentRequirements", "RequireBarometerForConditions", true, "Only show the Conditions line when a barometer is aboard.");
            RequireThermometerForTemperature = config.Bind("EquipmentRequirements", "RequireThermometerForTemperature", true, "Only show Temperature when a thermometer is aboard.");
            RequireHygrometerForHumidity = config.Bind("EquipmentRequirements", "RequireHygrometerForHumidity", true, "Only show Humidity when a hygrometer is aboard.");
            RequireInclinometerForHeel = config.Bind("EquipmentRequirements", "RequireInclinometerForHeel", true, "Only show Heel when an inclinometer is aboard.");
            RequireChronometerForTime = config.Bind("EquipmentRequirements", "RequireChronometerForTime", true, "Only show Time when a chronometer or chronocompass is aboard.");

            ChronometerNames = config.Bind("EquipmentRequirements", "ChronometerItemNames", "chronometer,clock,chronocompass", "Comma-separated name fragments identifying a chronometer aboard.");
            ChronoCompassNames = config.Bind("EquipmentRequirements", "ChronoCompassItemNames", "chronocompass,83 chronometer", "Comma-separated name fragments identifying a chronocompass.");
            QuadrantNames = config.Bind("EquipmentRequirements", "QuadrantItemNames", "quadrant", "Comma-separated name fragments identifying a quadrant aboard.");
            SextantNames = config.Bind("EquipmentRequirements", "SextantItemNames", "quintant,sextant", "Comma-separated name fragments identifying a sextant aboard.");
            BarometerNames = config.Bind("EquipmentRequirements", "BarometerItemNames", "barometer", "Comma-separated name fragments identifying a barometer aboard.");
            ThermometerNames = config.Bind("EquipmentRequirements", "ThermometerItemNames", "thermometer", "Comma-separated name fragments identifying a thermometer aboard.");
            HygrometerNames = config.Bind("EquipmentRequirements", "HygrometerItemNames", "hygrometer", "Comma-separated name fragments identifying a hygrometer aboard.");
            InclinometerNames = config.Bind("EquipmentRequirements", "InclinometerItemNames", "inclinometer,binnacle", "Comma-separated name fragments identifying an inclinometer on the boat.");

            ShowTime = config.Bind("Environment", "ShowTime", true, "Show a Time line in the Weather section.");
            ShowTemperature = config.Bind("Environment", "ShowTemperature", true, "Show a Temperature line in the Weather section.");
            ShowHumidity = config.Bind("Environment", "ShowHumidity", true, "Show a Humidity line in the Environment section.");
            PreferLocalTime = config.Bind("Environment", "PreferLocalTime", false, "Show longitude-adjusted local time instead of Global (GMT) time.");
            TemperatureUnit = config.Bind("Environment", "TemperatureUnit", "auto", "'auto' follows the Climate mod's own unit setting, otherwise Celsius. Or force 'C' / 'F'.");

            QuadrantWindow = config.Bind("Navigation", "QuadrantWindow", "23:30-00:30", "Time window (local) in which a quadrant fixes Latitude.");
            ChronoCompassWindow = config.Bind("Navigation", "ChronoCompassWindow", "11:30-12:30", "Time window (local) in which a chronocompass fixes Latitude AND Longitude.");
            SextantNoonWindow = config.Bind("Navigation", "SextantNoonWindow", "11:30-12:30", "Sextant noon sight window (local).");
            SextantTimeSightWindows = config.Bind("Navigation", "SextantTimeSightWindows", "08:00-10:00,14:00-16:00", "Sextant time-sight windows (local).");
            SextantPolarisWindow = config.Bind("Navigation", "SextantPolarisWindow", "20:00-04:00", "Sextant Polaris window (local).");
            SextantTwilightWindows = config.Bind("Navigation", "SextantTwilightWindows", "05:00-06:00,18:00-19:00", "Sextant twilight windows (local).");
            PolarisNorthOnly = config.Bind("Navigation", "PolarisNorthernHemisphereOnly", true, "The Polaris sight only works north of the equator.");
            CoordLatAxis = config.Bind("Navigation", "LatitudeAxis", "z", "Which component (x/y/z) of GetGlobeCoords is Latitude.");
            CoordLonAxis = config.Bind("Navigation", "LongitudeAxis", "x", "Which component (x/y/z) of GetGlobeCoords is Longitude.");
            CoordUnitsPerDegree = config.Bind("Navigation", "CoordUnitsPerDegree", 1f, "Raw GetGlobeCoords units per degree.");
            CoordFlipLat = config.Bind("Navigation", "CoordFlipLat", false, "Invert the latitude sign.");
            CoordFlipLon = config.Bind("Navigation", "CoordFlipLon", false, "Invert the longitude sign.");
            CoordFormat = config.Bind("Navigation", "CoordinateFormat", "decimal", "'decimal' or 'degmin'.");
            FogBlocksSights = config.Bind("Navigation", "FogBlocksSights", true, "Dense fog from Random Encounters blocks celestial sights.");

            RefreshAllTokens();

            ChipLogNames.SettingChanged += delegate { ChipLogTokens = ParseTokens(ChipLogNames.Value); };
            CompassNames.SettingChanged += delegate { CompassTokens = ParseTokens(CompassNames.Value); };
            WindIndicatorNames.SettingChanged += delegate { WindIndicatorTokens = ParseTokens(WindIndicatorNames.Value); };
            ChronometerNames.SettingChanged += delegate { ChronometerTokens = ParseTokens(ChronometerNames.Value); };
            ChronoCompassNames.SettingChanged += delegate { ChronoCompassTokens = ParseTokens(ChronoCompassNames.Value); };
            QuadrantNames.SettingChanged += delegate { QuadrantTokens = ParseTokens(QuadrantNames.Value); };
            SextantNames.SettingChanged += delegate { SextantTokens = ParseTokens(SextantNames.Value); };
            BarometerNames.SettingChanged += delegate { BarometerTokens = ParseTokens(BarometerNames.Value); };
            ThermometerNames.SettingChanged += delegate { ThermometerTokens = ParseTokens(ThermometerNames.Value); };
            HygrometerNames.SettingChanged += delegate { HygrometerTokens = ParseTokens(HygrometerNames.Value); };
            InclinometerNames.SettingChanged += delegate { InclinometerTokens = ParseTokens(InclinometerNames.Value); };
        }

        private void RefreshAllTokens()
        {
            ChipLogTokens = ParseTokens(ChipLogNames.Value);
            CompassTokens = ParseTokens(CompassNames.Value);
            WindIndicatorTokens = ParseTokens(WindIndicatorNames.Value);
            ChronometerTokens = ParseTokens(ChronometerNames.Value);
            ChronoCompassTokens = ParseTokens(ChronoCompassNames.Value);
            QuadrantTokens = ParseTokens(QuadrantNames.Value);
            SextantTokens = ParseTokens(SextantNames.Value);
            BarometerTokens = ParseTokens(BarometerNames.Value);
            ThermometerTokens = ParseTokens(ThermometerNames.Value);
            HygrometerTokens = ParseTokens(HygrometerNames.Value);
            InclinometerTokens = ParseTokens(InclinometerNames.Value);
        }

        private static string[] ParseTokens(string commaList)
        {
            if (string.IsNullOrEmpty(commaList)) return new string[0];
            string[] parts = commaList.Split(new char[] { ',' });
            List<string> cleaned = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string trimmed = parts[i].Trim();
                if (trimmed.Length > 0) cleaned.Add(trimmed);
            }
            return cleaned.ToArray();
        }

        internal static bool KeyPressed(ConfigEntry<KeyCode> entry)
        {
            return entry != null && entry.Value != KeyCode.None && Input.GetKeyDown(entry.Value);
        }
    }
}