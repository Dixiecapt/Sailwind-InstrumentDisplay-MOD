using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace MarinersHUD
{
    internal class HudRenderer
    {
        private struct HudLine
        {
            public string Text;
            public Color Color;
        }

        private class HudSection
        {
            public string Name;
            public ConfigEntry<bool> Toggle;
            public List<HudLine> Lines = new List<HudLine>();
        }

        private readonly HudConfig _config;
        private readonly TelemetrySnapshot _snap;
        private readonly SoundingAndBuoyancy _sounding;
        private readonly ManualLogSource _logger;

        // Burden hysteresis (so the word can't flicker with waves)
        private int _burdenSevHeld = -2;
        private int _burdenSevCandidate = -2;
        private float _burdenSevTimer;
        private string _burdenLabelHeld = "---";
        private Color _burdenColorHeld = Color.gray;

        private Texture2D _panelTexture;
        private float _panelTextureAlpha = -1f;
        private Texture2D _lockClosedTex;
        private Texture2D _lockOpenTex;
        private Font _gameFont;
        private bool _fontSearched;

        // Drag state (only writes to config on MouseUp to avoid disk spam)
        private bool _isDragging;
        private Vector2 _dragOffset;
        private float _dragX;
        private float _dragY;

        internal HudRenderer(
            HudConfig config,
            TelemetrySnapshot snap,
            SoundingAndBuoyancy sounding,
            ManualLogSource logger)
        {
            _config = config;
            _snap = snap;
            _sounding = sounding;
            _logger = logger;
        }

        private Texture2D GetPanelTexture()
        {
            float alpha = Mathf.Clamp01(_config.PanelAlpha.Value);
            if (_panelTexture == null || Mathf.Abs(alpha - _panelTextureAlpha) > 0.01f)
            {
                if (_panelTexture == null)
                {
                    _panelTexture = new Texture2D(1, 1, TextureFormat.ARGB32, false);
                    _panelTexture.hideFlags = HideFlags.HideAndDontSave;
                }
                // Slightly warm-tinted dark, a nod to aged wood/parchment ink without a bright panel.
                _panelTexture.SetPixel(0, 0, new Color(0.09f, 0.07f, 0.04f, alpha));
                _panelTexture.Apply();
                _panelTextureAlpha = alpha;
            }
            return _panelTexture;
        }

        private Texture2D GetLockTexture(bool locked)
        {
            if (_lockClosedTex == null)
            {
                string[] closedRows = new string[]
                {
                    "............",
                    "....XXXX....",
                    "...X....X...",
                    "...X....X...",
                    "...X....X...",
                    "..XXXXXXXX..",
                    "..XXXXXXXX..",
                    "..XXX..XXX..",
                    "..XXX..XXX..",
                    "..XXXXXXXX..",
                    "..XXXXXXXX..",
                    "............"
                };
                _lockClosedTex = BuildIconTexture(closedRows);
            }
            if (_lockOpenTex == null)
            {
                string[] openRows = new string[]
                {
                    "......XXXX..",
                    ".....X....X.",
                    ".....X....X.",
                    ".....X......",
                    ".....X......",
                    "..XXXXXXXX..",
                    "..XXXXXXXX..",
                    "..XXX..XXX..",
                    "..XXX..XXX..",
                    "..XXXXXXXX..",
                    "..XXXXXXXX..",
                    "............"
                };
                _lockOpenTex = BuildIconTexture(openRows);
            }
            return locked ? _lockClosedTex : _lockOpenTex;
        }

        private static Texture2D BuildIconTexture(string[] rows)
        {
            int h = rows.Length;
            int w = rows[0].Length;
            Texture2D tex = new Texture2D(w, h, TextureFormat.ARGB32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Point;
            Color clear = new Color(0f, 0f, 0f, 0f);
            Color ink = new Color(0.99f, 0.97f, 0.92f, 1f);
            for (int y = 0; y < h; y++)
            {
                // Texture2D y=0 is the bottom row, so flip vertically.
                string row = rows[h - 1 - y];
                for (int x = 0; x < w; x++)
                {
                    tex.SetPixel(x, y, row[x] == 'X' ? ink : clear);
                }
            }
            tex.Apply();
            return tex;
        }

        private Font GetGameFont()
        {
            string want = _config.FontName.Value ?? "auto";
            if (want == "default") return null;
            if (_fontSearched) return _gameFont;
            _fontSearched = true;

            UnityEngine.Object[] fonts = Resources.FindObjectsOfTypeAll(typeof(Font));
            if (_config.DebugReadout.Value)
            {
                string names = string.Empty;
                for (int i = 0; i < fonts.Length; i++) names += (i > 0 ? ", " : string.Empty) + fonts[i].name;
                _logger.LogInfo("[" + MarinersHUDPlugin.PluginInfo.Name + "] Fonts loaded by the game: " + names);
            }
            for (int i = 0; i < fonts.Length; i++)
            {
                Font f = fonts[i] as Font;
                if (f == null) continue;
                string n = f.name ?? string.Empty;
                if (want != "auto")
                {
                    if (n.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0) { _gameFont = f; break; }
                }
                else
                {
                    if (n.IndexOf("Arial", StringComparison.OrdinalIgnoreCase) < 0 && n.Length > 0)
                    {
                        _gameFont = f;
                        break;
                    }
                }
            }
            if (_gameFont != null)
            {
                _logger.LogInfo("[" + MarinersHUDPlugin.PluginInfo.Name + "] Using game font: " + _gameFont.name);
            }
            return _gameFont;
        }

        private static string FormatCoord(float deg, bool isLat)
        {
            string hemi = isLat ? (deg >= 0f ? "N" : "S") : (deg >= 0f ? "E" : "W");
            float a = Mathf.Abs(deg);
            int d = (int)a;
            int m = (int)Mathf.Round((a - d) * 60f);
            if (m >= 60) { m = 0; d++; }
            string ds = isLat ? d.ToString("00") : d.ToString("000");
            return ds + "\u00B0" + m.ToString("00") + "' " + hemi;
        }

        private string FormatCoordDisplay(float deg, bool isLat)
        {
            string mode = _config.CoordFormat.Value ?? "decimal";
            if (mode.Trim().ToLowerInvariant() == "degmin") return FormatCoord(deg, isLat);
            return deg.ToString("F2") + "\u00B0";
        }

        private static string LastKnownSuffix(string fixTime)
        {
            if (string.IsNullOrEmpty(fixTime)) return "  (Last Known)";
            return "  (Last Known " + fixTime + ")";
        }

        internal void Draw()
        {
            if (!_snap.Valid || !_config.HudVisible.Value) return;

            float textAlpha = Mathf.Clamp01(_config.TextAlpha.Value);

            GUIStyle textStyle = new GUIStyle();
            textStyle.fontSize = _config.FontSize.Value;
            textStyle.fontStyle = FontStyle.Normal;
            Font gameFont = GetGameFont();
            if (gameFont != null) textStyle.font = gameFont;
            textStyle.normal.textColor = new Color(0.99f, 0.97f, 0.92f, textAlpha);

            GUIStyle headerStyle = new GUIStyle(textStyle);
            headerStyle.normal.textColor = new Color(0.99f, 0.97f, 0.92f, textAlpha * 0.85f);

            GUIStyle shadowStyle = new GUIStyle(textStyle);
            shadowStyle.normal.textColor = new Color(0f, 0f, 0f, textAlpha * 0.8f);
            bool drawShadow = _config.TextShadow.Value;

            GUIStyle bulletStyle = new GUIStyle(GUI.skin.button);
            bulletStyle.fontSize = 9;
            bulletStyle.padding = new RectOffset(0, 0, 0, 0);
            bulletStyle.margin = new RectOffset(0, 0, 0, 0);
            bulletStyle.alignment = TextAnchor.MiddleCenter;

            Color heelColor = (_snap.Heel > _snap.HeelLimit) ? Color.yellow : Color.white;
            Color damageColor = (_snap.HullDamagePct >= 95f) ? Color.red : (_snap.HullDamagePct > 15f) ? Color.yellow : Color.white;
            Color bilgeColor = _snap.Sunk ? Color.red : (_snap.BilgePct > 15f) ? Color.yellow : Color.white;
            Color clearanceColor = (_snap.KeelClearance <= 0.1f) ? Color.red : (_snap.KeelClearance < 2.0f) ? Color.yellow : Color.white;
            Color freeboardColor = (_snap.Freeboard <= 0.15f) ? Color.red : (_snap.Freeboard < 0.6f) ? Color.yellow : Color.white;

            string rawLabel; Color rawColor;
            int rawSev = _sounding.BuildBurden(out rawLabel, out rawColor);
            if (rawSev < 0)
            {
                _burdenSevHeld = -2; _burdenLabelHeld = rawLabel; _burdenColorHeld = rawColor;
            }
            else if (_burdenSevHeld < 0 || rawSev == _burdenSevHeld)
            {
                _burdenSevHeld = rawSev; _burdenLabelHeld = rawLabel; _burdenColorHeld = rawColor;
                _burdenSevCandidate = rawSev; _burdenSevTimer = 0f;
            }
            else
            {
                if (rawSev == _burdenSevCandidate) _burdenSevTimer += Time.deltaTime;
                else { _burdenSevCandidate = rawSev; _burdenSevTimer = 0f; }
                float need = rawSev > _burdenSevHeld ? 0.5f : 1.75f;
                if (_burdenSevTimer >= need)
                {
                    _burdenSevHeld = rawSev; _burdenLabelHeld = rawLabel; _burdenColorHeld = rawColor;
                    _burdenSevTimer = 0f;
                }
            }
            string burdenLabel = _burdenLabelHeld;
            Color burdenColor = _burdenColorHeld;
            int burdenSev = _burdenSevHeld;
            if (burdenSev >= 6)
            {
                float pulse = Mathf.PingPong(Time.time * 3.5f, 1f);
                burdenColor = Color.Lerp(new Color(1f, 0.85f, 0.85f), Color.red, pulse);
            }

            List<HudSection> sections = new List<HudSection>();
            HudSection current = null;

            Action<string, ConfigEntry<bool>> Section = delegate (string name, ConfigEntry<bool> toggle)
            {
                current = new HudSection();
                current.Name = name;
                current.Toggle = toggle;
                sections.Add(current);
            };
            Action<string, Color> Line = delegate (string text, Color color)
            {
                HudLine l = new HudLine();
                l.Text = text;
                l.Color = color;
                current.Lines.Add(l);
            };

            Color plain = Color.white;

            // Group 1: Instruments
            Section("Instruments", _config.ShowInstruments);
            if (_config.ShowInstruments.Value)
            {
                if (_snap.HasChipLog || !_config.RequireChipLog.Value)
                    Line("Speed    : " + _snap.SpeedKts.ToString("F1") + " kts", plain);
                if (_snap.HasCompass || !_config.RequireCompass.Value)
                    Line("Heading  : " + _snap.HeadingDeg.ToString("000") + "\u00B0 " + EnvironmentSampler.CompassPoint(_snap.HeadingDeg), plain);
                if (_snap.HasInclinometer || !_config.RequireInclinometerForHeel.Value)
                {
                    string heelText = _snap.Heel < 0.05f
                        ? "Heel     : 0.0\u00B0"
                        : "Heel     : " + _snap.Heel.ToString("F1") + "\u00B0 " + (_snap.HeelPort ? "Port" : "Stbd");
                    Line(heelText, heelColor);
                }
            }

            // Group 2: Cargo
            Section("Cargo", _config.ShowCargo);
            if (_config.ShowCargo.Value)
            {
                Line("Deadweight : " + _snap.DeadweightLbs.ToString("F0") + " lbs", burdenColor);
                Line("Freeboard  : " + _snap.Freeboard.ToString("F1") + " m", freeboardColor);
                Line("Burden     : " + burdenLabel, burdenColor);
                if (_config.DebugReadout.Value)
                {
                    Line("Hull: " + _snap.SelfMass.ToString("F0") + "  Parts: " + _snap.PartsMass.ToString("F0"), plain);
                    Line("Total Weight: " + (_snap.SelfMass + _snap.PartsMass + _snap.DeadweightLbs - _snap.BilgeEqLbs).ToString("F0"), plain);
                    Line("Bilge Eq: " + _snap.BilgeEqLbs.ToString("F0") + " lbs", plain);
                    Line("Boat: " + _snap.BoatName, plain);
                    Line("Freeboard/Hull: " + _snap.Freeboard.ToString("F2") + " / " + _snap.HullHeight.ToString("F2") +
                        " m  frac=" + (_snap.HullHeight > 0.01f ? (_snap.Freeboard / _snap.HullHeight).ToString("F3") : "n/a"), plain);
                    Line("Draft: " + _snap.Draft.ToString("F2") + " m  Beam: " +
                        (!float.IsNaN(_snap.BeamStable) ? _snap.BeamStable.ToString("F2") : "n/a") + " m", plain);
                    Line("HullCol: " + _snap.BeamSource, plain);
                    Line("Buoy: beam=" + (!float.IsNaN(_snap.BuoyBeam) ? _snap.BuoyBeam.ToString("F2") : "n/a") +
                        " depth=" + (!float.IsNaN(_snap.BuoyDepth) ? _snap.BuoyDepth.ToString("F2") : "n/a") +
                        " [" + _snap.BuoyDbg + "] keel=" + (!float.IsNaN(_snap.BuoyKeelLocalUp) ? _snap.BuoyKeelLocalUp.ToString("F2") : "n/a"), plain);
                    if (_snap.StabilityValid)
                        Line("Stab: CGtoKeel=" + _snap.CGaboveKeel.ToString("F2") + " GM=" + _snap.GM.ToString("F2") +
                            " GM/beam=" + _snap.GMoverBeam.ToString("F3"), plain);
                    else
                        Line("Stab: (not ready)", plain);
                    Line("List: heel=" + _snap.Heel.ToString("F1") + " immersion=" +
                        (_snap.ImmersionDeg >= 0f ? _snap.ImmersionDeg.ToString("F1") : "n/a") +
                        " ratio=" + (_snap.ListRatio >= 0f ? _snap.ListRatio.ToString("F2") : "n/a"), plain);
                }
            }

            // Group 3: Sounding
            Section("Sounding", _config.ShowSounding);
            if (_config.ShowSounding.Value)
            {
                string depthText;
                Color depthColor = plain;
                if (_snap.Grounded) { depthText = "Surf"; depthColor = Color.red; }
                else if (_snap.SeaDepth > 290f) depthText = "Deep Ocean";
                else if (_snap.SeaDepth < 1f) { depthText = "Shallows"; depthColor = Color.yellow; }
                else depthText = _snap.SeaDepth.ToString("F1") + " m";
                Line("Sea Depth      : " + depthText, depthColor);
                string clearanceText = _snap.Grounded ? "Grounded" : (_snap.KeelClearance > 290f ? "Safe" : _snap.KeelClearance.ToString("F1") + " m");
                Line("Keel Clearance : " + clearanceText, clearanceColor);
                if (_config.DebugReadout.Value)
                {
                    Line("Sounding Hit: " + _snap.KeelHitName, plain);
                    Line("Ground: " + _snap.DbgGroundInfo, plain);
                }
            }

            // Group 4: Status
            Section("Status", _config.ShowStatus);
            if (_config.ShowStatus.Value)
            {
                Line("Hull Integrity : " + (100f - _snap.HullDamagePct).ToString("F1") + "%", damageColor);
                Line("Bilge Water    : " + _snap.BilgePct.ToString("F1") + "%", bilgeColor);
            }

            // Group 5: Environment
            Section("Environment", _config.ShowWeather);
            if (_config.ShowWeather.Value)
            {
                if (_snap.HasWindIndicator || !_config.RequireWindIndicator.Value)
                    Line("Wind       : " + EnvironmentSampler.CompassPoint(_snap.WindFromDeg) + " " + EnvironmentSampler.WindWord(_snap.WindKts), plain);

                if (_snap.HasBarometer || !_config.RequireBarometerForConditions.Value)
                {
                    string conditionWord;
                    Color conditionColor;
                    if (_snap.PressureValid)
                    {
                        conditionWord = EnvironmentSampler.PressureWord(_snap.PressureMb);
                        if (_snap.PressureTrend > 0) conditionWord += " (rising)";
                        else if (_snap.PressureTrend < 0) conditionWord += " (falling)";
                        if (_snap.PressureMb < 965f) conditionColor = Color.red;
                        else if (_snap.PressureMb < 990f) conditionColor = Color.yellow;
                        else if (_snap.PressureMb < 1015f) conditionColor = Color.white;
                        else conditionColor = new Color(0.6f, 1f, 0.6f);
                    }
                    else
                    {
                        switch (_snap.ConditionSeverity)
                        {
                            case 3: conditionWord = "Tempest"; conditionColor = Color.red; break;
                            case 2: conditionWord = "Squally"; conditionColor = Color.yellow; break;
                            case 1: conditionWord = "Moderate"; conditionColor = Color.white; break;
                            default: conditionWord = "Fair"; conditionColor = new Color(0.6f, 1f, 0.6f); break;
                        }
                    }
                    Line("Conditions : " + conditionWord, conditionColor);
                    if (_config.DebugReadout.Value && _snap.PressureValid)
                        Line("Pressure   : " + _snap.PressureMb.ToString("F1") + " mb", plain);
                }

                if (_config.ShowTime.Value && _snap.TimeValid &&
                    (_snap.HasChronometer || !_config.RequireChronometerForTime.Value))
                {
                    Line("Time       : " + _snap.TimeText + (_config.PreferLocalTime.Value ? " Local" : " GMT"), plain);
                }

                if (_config.ShowTemperature.Value && _snap.TempValid &&
                    (_snap.HasThermometer || !_config.RequireThermometerForTemperature.Value))
                {
                    Line("Temp       : " + _snap.TempText, plain);
                }

                if (_config.ShowHumidity.Value && _snap.HumidityValid &&
                    (_snap.HasHygrometer || !_config.RequireHygrometerForHumidity.Value))
                {
                    Line("Humidity   : " + _snap.HumidityText, plain);
                }
            }

            // Group 6: Position - celestial navigation
            bool anyNavInstrument = _snap.HasQuadrant || _snap.HasChronoCompass || _snap.HasSextant;
            if (anyNavInstrument || (_config.DebugReadout.Value && _config.ShowPosition.Value))
            {
                Section("Position", _config.ShowPosition);
                if (_config.ShowPosition.Value)
                {
                    Color staleColor = new Color(0.62f, 0.62f, 0.62f);
                    bool canLon = _snap.HasChronoCompass || _snap.HasSextant;

                    if (_snap.NavLatEverFixed)
                        Line("Latitude   : " + FormatCoordDisplay(_snap.NavLatDeg, true) +
                            (_snap.NavLatFresh ? string.Empty : LastKnownSuffix(_snap.NavLatFixTimeText)), _snap.NavLatFresh ? plain : staleColor);
                    else
                        Line("Latitude   : ---", staleColor);

                    if (canLon)
                    {
                        if (_snap.NavLonEverFixed)
                            Line("Longitude  : " + FormatCoordDisplay(_snap.NavLonDeg, false) +
                                (_snap.NavLonFresh ? string.Empty : LastKnownSuffix(_snap.NavLonFixTimeText)), _snap.NavLonFresh ? plain : staleColor);
                        else
                            Line("Longitude  : ---", staleColor);
                    }

                    if (_config.DebugReadout.Value)
                    {
                        Line("Raw coords : " + _snap.DbgCoordsRaw, plain);
                        Line("Sun raw    : " + _snap.DbgSunRaw, plain);
                        Line("Dense fog  : " + (_snap.FogRunning ? "yes" : "no"), plain);
                    }
                }
            }

            // ---- Measure overall HUD footprint for dragging & clamping ----
            float lineHeight = _config.FontSize.Value + 3f;
            float padX = 5f;
            float padY = 3f;
            float gap = 3f;
            float bulletSize = 11f;
            float textIndent = bulletSize + 5f;
            float lockBarHeight = 16f;
            float lockBtnSize = 16f;

            float maxPanelWidth = 0f;
            float totalSectionsHeight = 0f;
            float[] sectionWidths = new float[sections.Count];
            float[] sectionContentWidths = new float[sections.Count];
            float[] sectionHeights = new float[sections.Count];

            for (int s = 0; s < sections.Count; s++)
            {
                HudSection section = sections[s];
                bool expanded = section.Toggle.Value;
                float contentWidth;
                if (expanded)
                {
                    contentWidth = 0f;
                    foreach (HudLine line in section.Lines)
                    {
                        Vector2 size = textStyle.CalcSize(new GUIContent(line.Text));
                        if (size.x > contentWidth) contentWidth = size.x;
                    }
                    if (section.Lines.Count == 0) contentWidth = headerStyle.CalcSize(new GUIContent(section.Name)).x;
                }
                else
                {
                    contentWidth = headerStyle.CalcSize(new GUIContent(section.Name)).x;
                }
                float panelWidth = padX + textIndent + contentWidth + padX;
                float height = expanded
                    ? Mathf.Max(1, section.Lines.Count) * lineHeight + padY * 2f
                    : lineHeight + padY * 2f;

                sectionContentWidths[s] = contentWidth;
                sectionWidths[s] = panelWidth;
                sectionHeights[s] = height;
                if (panelWidth > maxPanelWidth) maxPanelWidth = panelWidth;
                totalSectionsHeight += height + gap;
            }
            if (sections.Count > 0) totalSectionsHeight -= gap;

            // ---- Position & drag handling ----
            float x = _isDragging ? _dragX : _config.HudPosX.Value;
            float y = _isDragging ? _dragY : _config.HudPosY.Value;

            float maxX = Mathf.Max(0f, Screen.width - 40f);
            float maxY = Mathf.Max(0f, Screen.height - 40f);
            x = Mathf.Clamp(x, 0f, maxX);
            y = Mathf.Clamp(y, 0f, maxY);

            Rect lockBtnRect = new Rect(x, y, lockBtnSize, lockBtnSize);
            Rect totalBounds = new Rect(x, y, Mathf.Max(maxPanelWidth, lockBtnSize), lockBarHeight + gap + totalSectionsHeight);

            bool locked = _config.HudLocked.Value;
            if (locked)
            {
                _isDragging = false;
            }
            else
            {
                Event ev = Event.current;
                if (ev != null)
                {
                    if (ev.type == EventType.MouseDown && ev.button == 0 &&
                        totalBounds.Contains(ev.mousePosition) && !lockBtnRect.Contains(ev.mousePosition))
                    {
                        _isDragging = true;
                        _dragOffset = ev.mousePosition - new Vector2(x, y);
                        _dragX = x;
                        _dragY = y;
                        ev.Use();
                    }
                    else if (_isDragging && ev.type == EventType.MouseDrag && ev.button == 0)
                    {
                        _dragX = Mathf.Clamp(ev.mousePosition.x - _dragOffset.x, 0f, maxX);
                        _dragY = Mathf.Clamp(ev.mousePosition.y - _dragOffset.y, 0f, maxY);
                        x = _dragX;
                        y = _dragY;
                        lockBtnRect.x = x;
                        lockBtnRect.y = y;
                        ev.Use();
                    }
                    else if (_isDragging && ev.type == EventType.MouseUp && ev.button == 0)
                    {
                        _isDragging = false;
                        _config.HudPosX.Value = Mathf.Round(_dragX);
                        _config.HudPosY.Value = Mathf.Round(_dragY);
                        x = _config.HudPosX.Value;
                        y = _config.HudPosY.Value;
                        lockBtnRect.x = x;
                        lockBtnRect.y = y;
                        ev.Use();
                    }
                }
            }

            // ---- Draw padlock toggle button ----
            Texture2D panelTex = GetPanelTexture();
            Color prevColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, locked ? 0.35f : 0.85f);
            if (GUI.Button(lockBtnRect, GUIContent.none, bulletStyle))
            {
                _config.HudLocked.Value = !locked;
                _isDragging = false;
            }
            GUI.color = locked ? new Color(0.99f, 0.97f, 0.92f, textAlpha * 0.65f) : new Color(1f, 0.92f, 0.5f, textAlpha);
            GUI.DrawTexture(new Rect(lockBtnRect.x + 2f, lockBtnRect.y + 2f, 12f, 12f), GetLockTexture(locked));
            GUI.color = prevColor;

            if (!locked)
            {
                Rect hintRect = new Rect(lockBtnRect.xMax + 5f, lockBtnRect.y, 120f, lockBtnSize);
                if (drawShadow)
                {
                    GUI.Label(new Rect(hintRect.x + 1f, hintRect.y + 1f, hintRect.width, hintRect.height), "Drag to move", shadowStyle);
                }
                GUI.Label(hintRect, "Drag to move", headerStyle);
            }

            // ---- Draw sections ----
            float drawY = y + lockBarHeight + gap;
            for (int s = 0; s < sections.Count; s++)
            {
                HudSection section = sections[s];
                bool expanded = section.Toggle.Value;
                float contentWidth = sectionContentWidths[s];
                float panelWidth = sectionWidths[s];
                float height = sectionHeights[s];

                GUI.DrawTexture(new Rect(x, drawY, panelWidth, height), panelTex);

                prevColor = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.35f);
                if (GUI.Button(new Rect(x + padX, drawY + padY + (lineHeight - bulletSize) * 0.5f, bulletSize, bulletSize),
                        expanded ? "-" : "+", bulletStyle))
                {
                    section.Toggle.Value = !expanded;
                }
                GUI.color = prevColor;

                if (expanded)
                {
                    for (int i = 0; i < section.Lines.Count; i++)
                    {
                        HudLine line = section.Lines[i];
                        GUIStyle style = textStyle;
                        if (line.Color != Color.white)
                        {
                            style = new GUIStyle(textStyle);
                            Color c = line.Color;
                            c.a = textAlpha;
                            style.normal.textColor = c;
                        }
                        Rect lineRect = new Rect(x + padX + textIndent, drawY + padY + i * lineHeight, contentWidth + 4f, lineHeight + 4f);
                        if (drawShadow)
                        {
                            GUI.Label(new Rect(lineRect.x + 1f, lineRect.y + 1f, lineRect.width, lineRect.height),
                                line.Text, shadowStyle);
                        }
                        GUI.Label(lineRect, line.Text, style);
                    }
                }
                else
                {
                    Rect headerRect = new Rect(x + padX + textIndent, drawY + padY, contentWidth + 4f, lineHeight + 4f);
                    if (drawShadow)
                    {
                        GUI.Label(new Rect(headerRect.x + 1f, headerRect.y + 1f, headerRect.width, headerRect.height),
                            section.Name, shadowStyle);
                    }
                    GUI.Label(headerRect, section.Name, headerStyle);
                }

                drawY += height + gap;
            }
        }
    }
}