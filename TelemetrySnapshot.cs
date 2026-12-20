using UnityEngine;

namespace MarinersHUD
{
    internal class TelemetrySnapshot
    {
        // ---- Telemetry snapshot (computed in Update, drawn in OnGUI) ----
        internal bool Valid;
        internal float SpeedKts;
        internal float HeadingDeg;
        internal float Heel;
        internal bool HeelPort;
        internal float HeelLimit;
        internal float WindKts;
        internal float WindFromDeg;
        internal float HullDamagePct;
        internal float BilgePct;
        internal bool Sunk;
        internal float DeadweightLbs;
        internal float BilgeEqLbs;
        internal float SelfMass;
        internal float PartsMass;
        internal string BoatName = string.Empty;
        internal int ConditionSeverity; // 0 fair, 1 moderate, 2 squally, 3 tempest

        // Sounding / freeboard (throttled)
        internal float KeelClearance = 999f;
        internal float SeaDepth = 999f;
        internal bool Grounded;
        internal string DbgGroundInfo = "(none)";
        internal string KeelHitName = "(no hit)";
        internal float Freeboard;
        internal float HullHeight;          // keel-to-deck depth, for physics Burden
        internal float Draft;               // keel depth below the waterline
        internal bool FreeboardInitialized;
        internal float KeelY;               // world Y of the stable keel bottom
        internal string BeamSource = string.Empty; // debug: name of the collider read as the hull
        internal float BeamStable = float.NaN;     // hull full beam (width), stabilised
        internal float BuoyBeam = float.NaN;       // beam from the buoyancy blob grid
        internal float BuoyDepth = float.NaN;      // keel-to-top vertical span of the blob grid
        internal float BuoyKeelLocalUp = float.NaN;// lowest blob height along boat up (local)
        internal string BuoyDbg = string.Empty;
        internal float ImmersionDeg = -1f;  // debug: heel angle at which the low rail submerges
        internal float ListRatio = -1f;     // debug: heel / immersion angle
        internal bool BilgeRising;          // bilge water climbing (flooding) with an intact hull
        internal float HeelSmooth = -1f;    // smoothed heel (~3 s) for the list warning

        // Stability snapshot (metacentric-height estimate)
        internal bool StabilityValid;
        internal float GM;                  // estimated metacentric height (m)
        internal float GMoverBeam;          // GM / beam - scales across hull sizes
        internal float CGaboveKeel;         // combined centre of gravity height above keel (m)

        // Equipment flags (1 Hz scan)
        internal bool HasChipLog;
        internal bool HasCompass;
        internal bool HasWindIndicator;
        internal bool HasChronometer;
        internal bool HasChronoCompass;
        internal bool HasQuadrant;
        internal bool HasSextant;
        internal bool HasBarometer;
        internal bool HasThermometer;
        internal bool HasHygrometer;
        internal bool HasInclinometer;

        // Environment snapshot (1 Hz)
        internal bool PressureValid;
        internal float PressureMb;
        internal int PressureTrend; // -1 falling, 0 steady, +1 rising
        internal bool TimeValid;
        internal string TimeText = string.Empty;
        internal bool TempValid;
        internal string TempText = string.Empty;
        internal bool HumidityValid;
        internal string HumidityText = string.Empty;
        internal bool FogRunning;

        // Navigation state
        internal float NavLatDeg;
        internal float NavLonDeg;
        internal bool NavLatEverFixed;
        internal bool NavLonEverFixed;
        internal bool NavLatFresh;
        internal bool NavLonFresh;
        internal string NavLatFixTimeText = string.Empty;
        internal string NavLonFixTimeText = string.Empty;

        // Debug raws
        internal string DbgCoordsRaw = "(none)";
        internal string DbgSunRaw = "(none)";
    }
}