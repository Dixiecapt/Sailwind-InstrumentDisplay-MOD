using System;
using System.Collections;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace MarinersHUD
{
    internal class SoundingAndBuoyancy
    {
        // Collider names that belong to rigging (masts/stays/shrouds/sails), which on some modded
        // ships carry their own tall MeshColliders and must never be mistaken for the deck.
        private static readonly string[] RiggingTokens = new string[] {
            "mast", "stay", "shroud", "sail", "yard", "boom", "gaff", "sprit", "rigg",
            "halyard", "sheet", "vang", "spar", "topmast" };
        // Collider names that positively identify the hull/deck structure.
        private static readonly string[] HullDeckTokens = new string[] {
            "hull", "deck", "gunwale", "gunnel", "bulwark", "reinforced", "walk" };
        // Non-structural colliders that must NEVER be read as the hull: wind-shadow
        // triggers, fenders, sensors, etc.
        private static readonly string[] NonHullTokens = new string[] {
            "shadow", "fender", "trigger", "sensor", "detect", "zone", "region", "bound",
            "wind", "cloth", "flag", "rudder", "anchor", "oar", "ladder", "rope", "cannon" };

        private readonly HudConfig _config;
        private readonly TelemetrySnapshot _snap;
        private readonly ManualLogSource _logger;

        // Per-boat STABLE hull geometry
        private Transform _hullGeomBoat;
        private float _deckTopLocalStable = float.NaN;
        private float _keelBottomLocalStable = float.NaN;
        private float _maxFreeboardSeen;
        private bool _groundedLoggedState;

        // Buoyancy-grid derived hull dims (true hull, no rig)
        private Type _buoyancyType;
        private FieldInfo _buoyancyBlobsField;
        private Component[] _buoyComps;
        private Transform _buoyBoat;

        private Transform _meshBeamBoat;
        private float _meshBeam = float.NaN;
        private float _meshKeel = float.NaN;
        private int _meshBeamTries;

        // Burden debounce (rejects wave/glitch flicker)
        private int _burdenDispSev = -99;
        private string _burdenDispLabel = "Light";
        private int _burdenPendSev = -99;
        private string _burdenPendLabel = "Light";
        private float _burdenPendSince;

        internal SoundingAndBuoyancy(HudConfig config, TelemetrySnapshot snap, ManualLogSource logger)
        {
            _config = config;
            _snap = snap;
            _logger = logger;
        }

        internal void InitReflection()
        {
            // The game's own buoyancy grid ("blobs" = local hull sample points) is the true
            // hull shape - no masts/yards/bowsprit - so it gives a reliable beam on every hull,
            // including single-collider modded boats where the collider bounds are useless.
            _buoyancyType = AccessTools.TypeByName("Buoyancy");
            if (_buoyancyType != null)
                _buoyancyBlobsField = AccessTools.Field(_buoyancyType, "blobs");
        }

        private static bool ContainsToken(string name, string[] tokens)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (name.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static bool IsNonHullName(string name) { return ContainsToken(name, NonHullTokens); }
        private static bool IsRiggingName(string name) { return ContainsToken(name, RiggingTokens); }
        private static bool IsHullDeckName(string name) { return ContainsToken(name, HullDeckTokens); }

        // Weight axis: current freeboard as a fraction of hull depth -> 0..6
        private int WeightSeverity(float fb)
        {
            if (fb >= _config.FbLight.Value) return 0;         // Light
            if (fb >= _config.FbTrim.Value) return 1;          // Trim
            if (fb >= _config.FbLaden.Value) return 2;         // Laden
            if (fb >= _config.FbWeatherly.Value) return 3;     // Weatherly
            if (fb >= _config.FbDeep.Value) return 4;          // Deep (yellow)
            if (fb >= _config.FbOverburdened.Value) return 5;  // Overburdened (red)
            return 6;                                          // Awash
        }

        // Stability axis: worst of vertical top-heaviness (GM/beam) and off-centre list.
        private int StabilitySeverity()
        {
            int sev = 0;
            if (_snap.StabilityValid)
            {
                if (_snap.GMoverBeam < _config.DangerBelowGMBeam.Value) sev = 5;       // Crank
                else if (_snap.GMoverBeam < _config.TenderBelowGMBeam.Value) sev = 4;  // Tender
            }
            // List / deck-edge immersion from an off-centre load.
            _snap.ImmersionDeg = -1f;
            _snap.ListRatio = -1f;
            if (_config.ListFloodWarn.Value && _snap.FreeboardInitialized &&
                !float.IsNaN(_snap.BeamStable) && _snap.BeamStable > 0.5f)
            {
                float immersionDeg = Mathf.Atan2(_snap.Freeboard, _snap.BeamStable * 0.5f) * Mathf.Rad2Deg;
                if (immersionDeg >= 1f)
                {
                    _snap.ImmersionDeg = immersionDeg;
                    float heelForList = _snap.HeelSmooth >= 0f ? _snap.HeelSmooth : _snap.Heel;
                    float r = heelForList / immersionDeg;
                    _snap.ListRatio = r;
                    int listSev = 0;
                    if (r >= 1f) listSev = 6;                                       // rail under = Awash
                    else if (r >= _config.ListOverloadedFraction.Value) listSev = 5; // Crank
                    else if (r >= _config.ListLoadedFraction.Value) listSev = 4;     // Tender
                    if (listSev > sev) sev = listSev;
                }
            }
            return sev;
        }

        // Geometry-independent safety net (v3.0.2 configurable threshold).
        private int BilgeFloodSeverity()
        {
            if (!_config.BilgeFloodWarn.Value) return 0;
            if (_snap.HullDamagePct > 25f) return 0;   // real hull damage -> a leak, not overload
            float threshold = _config.BilgeFloodPct.Value;
            if (!_snap.BilgeRising || _snap.BilgePct < threshold) return 0;
            return _snap.BilgePct >= threshold + 3.5f ? 6 : 5; // filling fast -> Awash, else Crank
        }

        // Build the Burden word + colour from both axes. Returns the severity (0..6).
        internal int BuildBurden(out string label, out Color color)
        {
            if (!_snap.FreeboardInitialized || _snap.HullHeight <= 0.01f)
            {
                label = "---"; color = Color.gray; return -1;
            }
            float depthFrac = _snap.HullHeight > 0.01f ? _snap.Freeboard / _snap.HullHeight : 1f;
            int weightSev = WeightSeverity(depthFrac);
            bool stabEnabled = (_config.BurdenMode.Value ?? "stability").Trim().ToLowerInvariant() != "freeboard";
            int stabSev = stabEnabled ? StabilitySeverity() : 0;
            int bilgeSev = BilgeFloodSeverity();
            if (bilgeSev > stabSev) stabSev = bilgeSev;

            int overall = weightSev >= stabSev ? weightSev : stabSev;
            bool stabDrives = stabSev >= weightSev && stabSev >= 4;

            string rawLabel;
            switch (overall)
            {
                case 6: rawLabel = "Awash"; break;
                case 5: rawLabel = stabDrives ? "Crank" : "Overburdened"; break;
                case 4: rawLabel = stabDrives ? "Tender" : "Deep"; break;
                case 3: rawLabel = "Weatherly"; break;
                case 2: rawLabel = "Laden"; break;
                case 1: rawLabel = "Trim"; break;
                default: rawLabel = "Light"; break;
            }

            if (overall != _burdenPendSev)
            {
                _burdenPendSev = overall;
                _burdenPendLabel = rawLabel;
                _burdenPendSince = Time.time;
            }
            else
            {
                _burdenPendLabel = rawLabel;
            }
            if (_burdenDispSev < -1 || Time.time - _burdenPendSince >= _config.BurdenDebounce.Value)
            {
                _burdenDispSev = _burdenPendSev;
                _burdenDispLabel = _burdenPendLabel;
            }

            label = _burdenDispLabel;
            color = _burdenDispSev >= 5 ? Color.red : _burdenDispSev == 4 ? Color.yellow : Color.white;
            return _burdenDispSev;
        }

        // Read the game's buoyancy blob grid (local hull sample points, no rig) and derive the
        // TRUE hull beam and vertical span from it.
        private void UpdateBuoyancyDims(Transform boat)
        {
            if (_buoyancyType == null || _buoyancyBlobsField == null) { _snap.BuoyDbg = "no-type"; return; }
            if (_buoyBoat != boat || _buoyComps == null)
            {
                _buoyBoat = boat;
                Transform root = boat.root != null ? boat.root : boat;
                _buoyComps = root.GetComponentsInChildren(_buoyancyType, true);
            }
            if (_buoyComps == null || _buoyComps.Length == 0) { _snap.BuoyDbg = "no-comp"; return; }

            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            int n = 0;
            for (int c = 0; c < _buoyComps.Length; c++)
            {
                Component comp = _buoyComps[c];
                if (comp == null) continue;
                object raw;
                try { raw = _buoyancyBlobsField.GetValue(comp); }
                catch (Exception) { continue; }
                IEnumerable blobs = raw as IEnumerable;
                if (blobs == null) continue;
                Transform ct = comp.transform;
                foreach (object o in blobs)
                {
                    if (!(o is Vector3)) continue;
                    Vector3 v = boat.InverseTransformPoint(ct.TransformPoint((Vector3)o));
                    if (v.x < minX) minX = v.x; if (v.x > maxX) maxX = v.x;
                    if (v.y < minY) minY = v.y; if (v.y > maxY) maxY = v.y;
                    n++;
                }
            }
            if (n < 3)
            {
                TryMeshBeam(boat);
                if (!float.IsNaN(_meshBeam))
                {
                    _snap.BuoyBeam = _meshBeam;
                    _snap.BuoyDepth = float.NaN;
                    _snap.BuoyKeelLocalUp = _meshKeel;
                    _snap.BuoyDbg = "mesh b=" + _meshBeam.ToString("F1");
                    return;
                }
                _snap.BuoyDbg = "blobs=" + n + (_meshBeamTries > 8 ? " mesh:unreadable" : " mesh:...");
                _snap.BuoyBeam = float.NaN;
                return;
            }
            _snap.BuoyBeam = maxX - minX;
            _snap.BuoyDepth = maxY - minY;
            _snap.BuoyKeelLocalUp = minY;
            _snap.BuoyDbg = "ok n=" + n;
        }

        // Derive the true hull beam from hull mesh vertices, sliced to the lower hull.
        private void TryMeshBeam(Transform boat)
        {
            if (_meshBeamBoat != boat) { _meshBeamBoat = boat; _meshBeam = float.NaN; _meshKeel = float.NaN; _meshBeamTries = 0; }
            if (!float.IsNaN(_meshBeam) || _meshBeamTries > 8) return;
            _meshBeamTries++;

            Collider[] cols = boat.GetComponentsInChildren<Collider>(true);
            float bestBeam = float.NaN, bestKeel = float.NaN, bestArea = 0f;
            for (int c = 0; c < cols.Length; c++)
            {
                MeshCollider mc = cols[c] as MeshCollider;
                if (mc == null || mc.sharedMesh == null || !mc.sharedMesh.isReadable) continue;
                if (cols[c].GetComponentInParent<ItemRigidbody>() != null) continue;
                if (IsNonHullName(cols[c].name)) continue;
                Vector3[] verts = mc.sharedMesh.vertices;
                if (verts.Length < 12) continue;
                Transform mt = mc.transform;
                float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
                for (int i = 0; i < verts.Length; i++)
                {
                    float y = boat.InverseTransformPoint(mt.TransformPoint(verts[i])).y;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
                if (maxY - minY < 0.5f) continue;
                if (minY < -30f || minY > 5f || (maxY - minY) > 60f) continue;
                float cut = minY + (maxY - minY) * 0.45f;
                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
                float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 p = boat.InverseTransformPoint(mt.TransformPoint(verts[i]));
                    if (p.y > cut) continue;
                    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                    if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
                }
                float beam = maxX - minX;
                if (beam < 0.5f || beam > 60f) continue;
                float area = beam * (maxZ - minZ);
                if (area > bestArea) { bestArea = area; bestBeam = beam; bestKeel = minY; }
            }
            if (!float.IsNaN(bestBeam)) { _meshBeam = bestBeam; _meshKeel = bestKeel; }
        }

        internal void UpdateSounding(Transform boat, Rigidbody boatRigidbody)
        {
            _snap.KeelClearance = 999f;
            _snap.SeaDepth = 999f;
            _snap.Grounded = false;
            _snap.KeelHitName = "(no hit)";

            Vector3 boatUp = boat.up;
            Vector3 boatRight = boat.right;
            Vector3 boatPos = boat.position;
            float hullBottomLocal = float.PositiveInfinity;
            float namedDeckTopLocal = float.NegativeInfinity;
            float fallbackTopLocal = float.NegativeInfinity;
            float fallbackVolume = -1f;
            float fallbackBeamHalf = 0f;
            string fallbackName = "(none)";
            Collider[] boatColliders = boat.GetComponentsInChildren<Collider>();
            foreach (Collider col in boatColliders)
            {
                if (col == null || col.isTrigger || !col.enabled) continue;
                if (col.GetComponentInParent<ItemRigidbody>() != null) continue;
                if (IsNonHullName(col.name)) continue;
                Bounds b = col.bounds;

                Vector3 c = b.center;
                Vector3 e = b.extents;
                float colMinLocal = float.PositiveInfinity;
                float colMaxLocal = float.NegativeInfinity;
                float colMaxLateral = 0f;
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 corner = new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z);
                            Vector3 rel = corner - boatPos;
                            float localH = Vector3.Dot(rel, boatUp);
                            if (localH < colMinLocal) colMinLocal = localH;
                            if (localH > colMaxLocal) colMaxLocal = localH;
                            float lat = Mathf.Abs(Vector3.Dot(rel, boatRight));
                            if (lat > colMaxLateral) colMaxLateral = lat;
                        }

                if (colMinLocal < hullBottomLocal) hullBottomLocal = colMinLocal;

                string cn = col.name;
                if (IsRiggingName(cn)) continue;

                if (IsHullDeckName(cn))
                {
                    if (colMaxLocal > namedDeckTopLocal) namedDeckTopLocal = colMaxLocal;
                }

                float volume = b.size.x * b.size.y * b.size.z;
                if (volume > fallbackVolume)
                {
                    fallbackVolume = volume;
                    fallbackTopLocal = colMaxLocal;
                    fallbackBeamHalf = colMaxLateral;
                    fallbackName = cn;
                }
            }
            _snap.BeamSource = fallbackName;
            if (float.IsPositiveInfinity(hullBottomLocal)) hullBottomLocal = 0f;

            float deckTopLocal = !float.IsNegativeInfinity(namedDeckTopLocal) ? namedDeckTopLocal : fallbackTopLocal;

            if (_hullGeomBoat != boat)
            {
                _hullGeomBoat = boat;
                _deckTopLocalStable = float.NaN;
                _keelBottomLocalStable = float.NaN;
                _snap.BeamStable = float.NaN;
                _maxFreeboardSeen = 0f;
                _buoyComps = null; _buoyBoat = null;
                _snap.BuoyBeam = float.NaN; _snap.BuoyDepth = float.NaN; _snap.BuoyKeelLocalUp = float.NaN;
            }
            UpdateBuoyancyDims(boat);
            float beamRaw = !float.IsNaN(_snap.BuoyBeam) ? _snap.BuoyBeam : fallbackBeamHalf * 2f;
            if (beamRaw > 0.1f)
            {
                if (float.IsNaN(_snap.BeamStable)) _snap.BeamStable = beamRaw;
                else if (Mathf.Abs(beamRaw - _snap.BeamStable) <= _snap.BeamStable * 0.35f + 0.5f)
                    _snap.BeamStable = Mathf.Lerp(_snap.BeamStable, beamRaw, 0.04f);
            }
            if (!float.IsNegativeInfinity(deckTopLocal))
            {
                if (float.IsNaN(_deckTopLocalStable)) _deckTopLocalStable = deckTopLocal;
                else if (Mathf.Abs(deckTopLocal - _deckTopLocalStable) <= Mathf.Abs(_deckTopLocalStable) * 0.35f + 0.5f)
                    _deckTopLocalStable = Mathf.Lerp(_deckTopLocalStable, deckTopLocal, 0.04f);
            }
            if (float.IsNaN(_keelBottomLocalStable)) _keelBottomLocalStable = hullBottomLocal;
            else if (Mathf.Abs(hullBottomLocal - _keelBottomLocalStable) <= Mathf.Abs(_keelBottomLocalStable) * 0.35f + 0.5f)
                _keelBottomLocalStable = Mathf.Lerp(_keelBottomLocalStable, hullBottomLocal, 0.04f);

            float deckTopUse = float.IsNaN(_deckTopLocalStable) ? deckTopLocal : _deckTopLocalStable;
            float keelUse = float.IsNaN(_keelBottomLocalStable) ? hullBottomLocal : _keelBottomLocalStable;

            float hullBottomY = boatPos.y + hullBottomLocal * boatUp.y;
            float keelYStable = boatPos.y + keelUse * boatUp.y;
            float hullTopY = float.IsNegativeInfinity(deckTopLocal)
                ? float.NegativeInfinity
                : boatPos.y + deckTopUse * boatUp.y;

            float waterY = 0f;
            Ocean oceanInstance = Ocean.Singleton;
            if (oceanInstance != null)
            {
                Vector3 f = boat.forward; f.y = 0f; f = f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
                Vector3 r = boat.right; r.y = 0f; r = r.sqrMagnitude > 0.0001f ? r.normalized : Vector3.right;
                float halfLen = Mathf.Max(2f, (deckTopLocal - hullBottomLocal) * 1.5f);
                float halfBeam = Mathf.Max(1.5f, halfLen * 0.4f);
                Vector3 p = boat.position;
                float sum = 0f; int n = 0;
                Vector3[] offsets = new Vector3[] {
                    Vector3.zero,
                    f * halfLen, f * -halfLen,
                    r * halfBeam, r * -halfBeam
                };
                for (int i = 0; i < offsets.Length; i++)
                {
                    Vector3 s = p + offsets[i];
                    sum += oceanInstance.GetWaterHeightAtLocation2(s.x, s.z);
                    n++;
                }
                waterY = sum / n;
            }

            if (!float.IsNegativeInfinity(hullTopY))
            {
                float hullHeight = deckTopUse - keelUse;
                _snap.HullHeight = hullHeight;
                _snap.KeelY = keelYStable;
                _snap.Draft = waterY - keelYStable;
                if (_snap.Draft < 0f) _snap.Draft = 0f;
                float freeboardNow = hullTopY - waterY;
                if (freeboardNow < 0f) freeboardNow = 0f;
                if (hullHeight > 0f && freeboardNow > hullHeight) freeboardNow = hullHeight;
                if (!_snap.FreeboardInitialized)
                {
                    _snap.Freeboard = freeboardNow;
                    _snap.Draft = waterY - keelYStable;
                    if (_snap.Draft < 0f) _snap.Draft = 0f;
                    _snap.FreeboardInitialized = true;
                }
                else
                {
                    // Note: matches v3.0.2 smoothing rate
                    float k = 1f - Mathf.Exp(-1f / 35f);
                    _snap.Freeboard = Mathf.Lerp(_snap.Freeboard, freeboardNow, k);
                    _snap.Draft = Mathf.Lerp(_snap.Draft, Mathf.Max(0f, waterY - keelYStable), k);
                }
                if (_snap.Freeboard > _maxFreeboardSeen) _maxFreeboardSeen = _snap.Freeboard;
                else _maxFreeboardSeen = Mathf.Lerp(_maxFreeboardSeen, _snap.Freeboard, 0.0005f);
            }

            Transform walkCol = null;
            Transform boatModel = null;
            BoatRefs refs = boat.GetComponent<BoatRefs>();
            if (refs != null)
            {
                walkCol = refs.walkCol;
                boatModel = refs.boatModel;
            }

            Vector3 origin = new Vector3(boat.position.x, boat.position.y + 5f, boat.position.z);
            int mask = Physics.DefaultRaycastLayers & ~(1 << 8) & ~(1 << 4);
            int customWaterLayer = LayerMask.NameToLayer("water");
            if (customWaterLayer >= 0) mask &= ~(1 << customWaterLayer);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 300f, mask, QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestY = float.NegativeInfinity;
            string bestName = string.Empty;
            bool foundAny = false;
            float bestAnyY = float.NegativeInfinity;
            string bestAnyName = string.Empty;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || c.attachedRigidbody != null) continue;
                Transform t = c.transform;
                if (t.IsChildOf(boat)) continue;
                if (walkCol != null && t.IsChildOf(walkCol)) continue;
                if (boatModel != null && t.IsChildOf(boatModel)) continue;
                if (c.gameObject.tag == "WalkColBoat") continue;
                string rootName = t.root != null ? t.root.name : string.Empty;
                if (rootName.StartsWith("BOAT", StringComparison.OrdinalIgnoreCase)) continue;
                if (rootName.StartsWith("WALK", StringComparison.OrdinalIgnoreCase)) continue;

                string candName = c.name;
                bool shipLike = IsHullDeckName(candName) || IsRiggingName(candName) ||
                    candName.IndexOf("player", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    candName.IndexOf("boat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rootName.IndexOf("player", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!shipLike && hits[i].point.y <= waterY + 2f && (!foundAny || hits[i].point.y > bestAnyY))
                {
                    foundAny = true;
                    bestAnyY = hits[i].point.y;
                    bestAnyName = c.name;
                }

                if (hits[i].point.y > hullBottomY + 0.05f) continue;

                if (!found || hits[i].point.y > bestY)
                {
                    found = true;
                    bestY = hits[i].point.y;
                    bestName = c.name;
                }
            }

            if (_config.DebugReadout.Value)
            {
                _snap.DbgGroundInfo = (foundAny ? bestAnyName + " gY=" + bestAnyY.ToString("F2") : "(none)") +
                    "  kY=" + hullBottomY.ToString("F2") + "  wY=" + waterY.ToString("F2");
            }

            bool groundedNow = foundAny && bestAnyY >= hullBottomY - 0.02f;
            if (groundedNow != _groundedLoggedState)
            {
                _groundedLoggedState = groundedNow;
                if (_config.DebugReadout.Value)
                {
                    _logger.LogInfo("[" + MarinersHUDPlugin.PluginInfo.Name + "] Ground state -> " +
                        (groundedNow ? "GROUNDED" : "afloat") +
                        "  hit='" + (foundAny ? bestAnyName : "(none)") +
                        "'  groundY=" + bestAnyY.ToString("F2") +
                        "  keelY=" + hullBottomY.ToString("F2") +
                        "  waterY=" + waterY.ToString("F2"));
                }
            }
            if (groundedNow)
            {
                _snap.Grounded = true;
                _snap.KeelClearance = 0f;
                float depthAtBoat = waterY - bestAnyY;
                if (depthAtBoat < 0f) depthAtBoat = 0f;
                _snap.SeaDepth = depthAtBoat;
                _snap.KeelHitName = bestAnyName;
            }
            else if (found)
            {
                _snap.KeelClearance = hullBottomY - bestY;
                if (_snap.KeelClearance < 0f) _snap.KeelClearance = 0f;
                _snap.SeaDepth = boat.position.y - bestY;
                _snap.KeelHitName = bestName;
            }
        }
    }
}