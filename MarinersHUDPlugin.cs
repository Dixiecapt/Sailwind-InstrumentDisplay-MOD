using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

// Instrument Display - a minimal, customizable vessel telemetry overlay for Sailwind.
// A derivative of BoatStatusHUD by luizbag (https://github.com/luizbag/BoatStatusHUD),
// reorganized and extended to work across stock and modded ships. Maintained by Dixiecapt.
namespace MarinersHUD
{
    [BepInPlugin(PluginInfo.GUID, PluginInfo.Name, PluginInfo.Version)]
    public class MarinersHUDPlugin : BaseUnityPlugin
    {
        public static class PluginInfo
        {
            // GUID is kept from v1 so existing user configs remain valid. Do not change.
            public const string GUID = "com.dixiecapt.sailwind.marinershud";
            public const string Name = "InstrumentDisplay";
            public const string Version = "4.0.0";
        }

        public static BoatDamage CurrentBoatDamage;

        private static readonly AccessTools.FieldRef<BoatMass, float> SelfMassRef =
            AccessTools.FieldRefAccess<BoatMass, float>("selfMass");
        private static readonly AccessTools.FieldRef<BoatMass, float> PartsMassRef =
            AccessTools.FieldRefAccess<BoatMass, float>("partsMass");
        private static readonly AccessTools.FieldRef<BoatMass, List<ItemRigidbody>> ItemsOnBoatRef =
            AccessTools.FieldRefAccess<BoatMass, List<ItemRigidbody>>("itemsOnBoat");
        private static readonly AccessTools.FieldRef<WeatherStorms, float> CloudyBorderRef =
            AccessTools.FieldRefAccess<WeatherStorms, float>("cloudyBorder");
        private static readonly AccessTools.FieldRef<WeatherStorms, float> RainBorderRef =
            AccessTools.FieldRefAccess<WeatherStorms, float>("rainBorder");

        private const float PlayerMassLbs = 160f; // the game adds exactly this for the player in BoatMass.UpdateMass

        private HudConfig _config;
        private TelemetrySnapshot _snap;
        private EquipmentScanner _scanner;
        private EnvironmentSampler _env;
        private SoundingAndBuoyancy _sounding;
        private HudRenderer _renderer;

        // Cached per-boat components so Update() does not call GetComponent every frame.
        private Transform _cachedBoat;
        private BoatDamage _cachedBoatDamage;
        private Rigidbody _cachedBoatRigidbody;
        private BoatMass _cachedBoatMass;

        private float _keelTimer;
        private float _equipScanTimer;
        private float _bilgePrevSample;

        private void Awake()
        {
            try
            {
                _config = new HudConfig();
                _config.Bind(Config);

                _snap = new TelemetrySnapshot();

                Type invSlotType = AccessTools.TypeByName("GPButtonInventorySlot");
                FieldInfo invSlotsField = invSlotType != null ? AccessTools.Field(invSlotType, "inventorySlots") : null;
                FieldInfo invCurrentItemField = invSlotType != null ? AccessTools.Field(invSlotType, "currentItem") : null;

                _scanner = new EquipmentScanner(_config, _snap, ItemsOnBoatRef, invSlotsField, invCurrentItemField);
                _env = new EnvironmentSampler(_config, _snap, Logger, CloudyBorderRef, RainBorderRef);
                _env.InitReflection();

                _sounding = new SoundingAndBuoyancy(_config, _snap, Logger);
                _sounding.InitReflection();

                _renderer = new HudRenderer(_config, _snap, _sounding, Logger);

                Harmony harmony = new Harmony(PluginInfo.GUID);
                harmony.PatchAll();
                Logger.LogInfo("[" + PluginInfo.Name + "] Telemetry system successfully initialized.");
            }
            catch (Exception ex)
            {
                Logger.LogError("[" + PluginInfo.Name + "] Critical failure hook mapping: " + ex.Message);
            }
        }

        private void Update()
        {
            if (HudConfig.KeyPressed(_config.HudToggleKey)) _config.HudVisible.Value = !_config.HudVisible.Value;
            if (HudConfig.KeyPressed(_config.InstrumentsToggleKey)) _config.ShowInstruments.Value = !_config.ShowInstruments.Value;
            if (HudConfig.KeyPressed(_config.CargoToggleKey)) _config.ShowCargo.Value = !_config.ShowCargo.Value;
            if (HudConfig.KeyPressed(_config.SoundingToggleKey)) _config.ShowSounding.Value = !_config.ShowSounding.Value;
            if (HudConfig.KeyPressed(_config.StatusToggleKey)) _config.ShowStatus.Value = !_config.ShowStatus.Value;
            if (HudConfig.KeyPressed(_config.WeatherToggleKey)) _config.ShowWeather.Value = !_config.ShowWeather.Value;
            if (HudConfig.KeyPressed(_config.PositionToggleKey)) _config.ShowPosition.Value = !_config.ShowPosition.Value;

            _snap.Valid = false;
            if (!GameState.playing || GameState.justStarted || GameState.lastBoat == null) return;
            if (_config.HideWhenAshore.Value && GameState.currentBoat == null) return;

            Transform boat = GameState.lastBoat;
            if (boat != _cachedBoat)
            {
                _cachedBoat = boat;
                _cachedBoatDamage = boat.GetComponent<BoatDamage>();
                _cachedBoatRigidbody = boat.GetComponent<Rigidbody>();
                _cachedBoatMass = boat.GetComponent<BoatMass>();
                _equipScanTimer = 0f;
            }

            BoatDamage boatDamage = _cachedBoatDamage;
            Rigidbody boatRigidbody = _cachedBoatRigidbody;
            BoatMass boatMass = _cachedBoatMass;
            if (boatDamage == null || boatRigidbody == null) return;

            // --- Instruments ---
            float forwardSpeed = Vector3.Dot(boatRigidbody.velocity, boat.forward);
            _snap.SpeedKts = forwardSpeed * 1.94384f;
            if (Mathf.Abs(_snap.SpeedKts) < 0.1f) _snap.SpeedKts = 0f;

            Vector3 fwd = boat.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 0.0001f)
            {
                float heading = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                if (heading < 0f) heading += 360f;
                _snap.HeadingDeg = heading;
            }

            _snap.Heel = Vector3.Angle(boat.up, Vector3.up);
            if (_snap.HeelSmooth < 0f) _snap.HeelSmooth = _snap.Heel;
            else _snap.HeelSmooth = Mathf.Lerp(_snap.HeelSmooth, _snap.Heel, 1f - Mathf.Exp(-Time.deltaTime / 3f));
            _snap.HeelPort = boat.right.y > 0f;
            _snap.HeelLimit = boatDamage.safeAngleLimit;

            // --- Weather ---
            Vector3 apparentWind = Wind.currentWind - boatRigidbody.velocity;
            _snap.WindKts = apparentWind.magnitude;
            Vector3 windFrom = -apparentWind;
            windFrom.y = 0f;
            if (windFrom.sqrMagnitude > 0.0001f)
            {
                float fromDeg = Mathf.Atan2(windFrom.x, windFrom.z) * Mathf.Rad2Deg;
                if (fromDeg < 0f) fromDeg += 360f;
                _snap.WindFromDeg = fromDeg;
            }
            _env.UpdateConditions();

            // --- Status ---
            _snap.HullDamagePct = boatDamage.hullDamage * 100f;
            _snap.BilgePct = boatDamage.waterLevel * 100f;
            _snap.Sunk = boatDamage.sunk;
            _snap.BoatName = boat.name;

            float buoyancyFraction = Mathf.Lerp(1f, 0.66f, (boatDamage.waterLevel - 0.5f) * 2f);
            _snap.BilgeEqLbs = 0f;
            if (buoyancyFraction < 0.999f)
            {
                _snap.BilgeEqLbs = boatRigidbody.mass * (1f / buoyancyFraction - 1f);
            }

            // --- Stability ---
            bool cgRangeReady = _snap.KeelY != 0f && _snap.HullHeight > 0.1f;
            _snap.StabilityValid = false;
            if (_snap.Draft > 0.05f && !float.IsNaN(_snap.BeamStable) && _snap.BeamStable > 0.1f && cgRangeReady)
            {
                float cgY = Mathf.Clamp(boatRigidbody.worldCenterOfMass.y, _snap.KeelY, _snap.KeelY + _snap.HullHeight);
                float kg = cgY - _snap.KeelY;
                float kb = _snap.Draft * 0.5f;
                float bm = (_snap.BeamStable * _snap.BeamStable) / (12f * _snap.Draft);
                _snap.CGaboveKeel = kg;
                _snap.GM = kb + bm - kg;
                _snap.GMoverBeam = _snap.GM / _snap.BeamStable;
                _snap.StabilityValid = true;
            }

            // --- Equipment + Cargo Weight + Environment (1 Hz, single pass over itemsOnBoat) ---
            _equipScanTimer -= Time.deltaTime;
            if (_equipScanTimer <= 0f)
            {
                _equipScanTimer = 1f;
                float itemsWeight = _scanner.ScanInstruments(boatMass);
                if (boatMass != null)
                {
                    _snap.SelfMass = SelfMassRef(boatMass);
                    _snap.PartsMass = PartsMassRef(boatMass);
                }
                else
                {
                    _snap.SelfMass = 0f;
                    _snap.PartsMass = 0f;
                }
                bool playerAboard = GameState.currentBoat != null && GameState.currentBoat.parent == boat;
                _snap.DeadweightLbs = itemsWeight + _snap.BilgeEqLbs + (playerAboard ? PlayerMassLbs : 0f);

                _env.UpdateEnvironmentReadings();
                _env.UpdateNavigation();
                _snap.BilgeRising = (_snap.BilgePct - _bilgePrevSample) > 0.2f;
                _bilgePrevSample = _snap.BilgePct;
            }
            _env.UpdateTimeReading();

            // --- Sounding + Freeboard (0.2s) ---
            _keelTimer -= Time.deltaTime;
            if (_keelTimer <= 0f)
            {
                _keelTimer = 0.2f;
                _sounding.UpdateSounding(boat, boatRigidbody);
            }

            _snap.Valid = true;
        }

        private void OnGUI()
        {
            _renderer.Draw();
        }
    }
}