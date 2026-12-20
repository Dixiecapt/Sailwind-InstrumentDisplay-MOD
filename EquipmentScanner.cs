using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MarinersHUD
{
    internal class EquipmentScanner
    {
        private class InstrumentFlags
        {
            public bool ChipLog;
            public bool Compass;
            public bool WindIndicator;
            public bool Chronometer;
            public bool ChronoCompass;
            public bool Quadrant;
            public bool Sextant;
            public bool Barometer;
            public bool Thermometer;
            public bool Hygrometer;
            public bool Inclinometer;
        }

        private readonly HudConfig _config;
        private readonly TelemetrySnapshot _snap;
        private readonly AccessTools.FieldRef<BoatMass, List<ItemRigidbody>> _itemsOnBoatRef;
        private readonly FieldInfo _invSlotsField;
        private readonly FieldInfo _invCurrentItemField;

        internal EquipmentScanner(
            HudConfig config,
            TelemetrySnapshot snap,
            AccessTools.FieldRef<BoatMass, List<ItemRigidbody>> itemsOnBoatRef,
            FieldInfo invSlotsField,
            FieldInfo invCurrentItemField)
        {
            _config = config;
            _snap = snap;
            _itemsOnBoatRef = itemsOnBoatRef;
            _invSlotsField = invSlotsField;
            _invCurrentItemField = invCurrentItemField;
        }

        internal static bool NameMatchesAny(string name, string[] tokens)
        {
            if (string.IsNullOrEmpty(name) || tokens == null || tokens.Length == 0) return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (name.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private void ScanItemForInstruments(string itemName, Component itemComp, InstrumentFlags f)
        {
            if (!f.ChipLog && NameMatchesAny(itemName, _config.ChipLogTokens)) f.ChipLog = true;
            if (!f.Compass && NameMatchesAny(itemName, _config.CompassTokens)) f.Compass = true;
            if (!f.WindIndicator && NameMatchesAny(itemName, _config.WindIndicatorTokens)) f.WindIndicator = true;
            if (!f.ChronoCompass && NameMatchesAny(itemName, _config.ChronoCompassTokens)) f.ChronoCompass = true;
            if (!f.Chronometer && NameMatchesAny(itemName, _config.ChronometerTokens)) f.Chronometer = true;
            if (!f.Quadrant && NameMatchesAny(itemName, _config.QuadrantTokens)) f.Quadrant = true;
            if (!f.Sextant && NameMatchesAny(itemName, _config.SextantTokens)) f.Sextant = true;
            if (!f.Barometer && NameMatchesAny(itemName, _config.BarometerTokens)) f.Barometer = true;
            if (!f.Thermometer && NameMatchesAny(itemName, _config.ThermometerTokens)) f.Thermometer = true;
            if (!f.Hygrometer && NameMatchesAny(itemName, _config.HygrometerTokens)) f.Hygrometer = true;
            if (!f.Inclinometer && NameMatchesAny(itemName, _config.InclinometerTokens)) f.Inclinometer = true;

            // Kemy's Navigation Tools binnacle houses both a compass and an inclinometer.
            if ((!f.Compass || !f.Inclinometer) &&
                !string.IsNullOrEmpty(itemName) &&
                itemName.IndexOf("binnacle", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                f.Compass = true;
                f.Inclinometer = true;
            }

            // Component-type detection for modded instruments (more robust than names).
            if (itemComp != null && (!f.Barometer || !f.Thermometer || !f.Hygrometer || !f.Inclinometer || !f.Compass))
            {
                Component[] comps = itemComp.GetComponents<Component>();
                for (int i = 0; i < comps.Length; i++)
                {
                    if (comps[i] == null) continue;
                    string typeName = comps[i].GetType().Name;
                    if (!f.Barometer && typeName == "ShipItemBarometer") f.Barometer = true;
                    else if (!f.Thermometer && typeName == "ShipItemThermometer") f.Thermometer = true;
                    else if (!f.Hygrometer && typeName == "ShipItemHygrometer") f.Hygrometer = true;
                    else if (!f.Inclinometer && typeName == "Inclinometer") f.Inclinometer = true;
                    else if (typeName == "Binnacle") { f.Compass = true; f.Inclinometer = true; }
                }
            }
        }

        // Single 1 Hz pass over BoatMass.itemsOnBoat (loose, nailed, wall-attached, crated)
        // and GPButtonInventorySlot.inventorySlots (player pockets).
        // Returns total mass of items aboard the boat.
        internal float ScanInstruments(BoatMass boatMass)
        {
            InstrumentFlags f = new InstrumentFlags();
            float itemsWeight = 0f;

            if (boatMass != null)
            {
                List<ItemRigidbody> items = _itemsOnBoatRef(boatMass);
                if (items != null)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        ItemRigidbody item = items[i];
                        if (item == null) continue;
                        Rigidbody itemBody = item.GetBody();
                        if (itemBody != null)
                        {
                            itemsWeight += itemBody.mass;
                        }
                        ScanItemForInstruments(item.name, item, f);
                    }
                }
            }

            if (_invSlotsField != null && _invCurrentItemField != null)
            {
                try
                {
                    object slotsRaw = _invSlotsField.GetValue(null);
                    IEnumerable slots = slotsRaw as IEnumerable;
                    if (slots != null)
                    {
                        foreach (object slotObj in slots)
                        {
                            if (slotObj == null) continue;
                            Component held = _invCurrentItemField.GetValue(slotObj) as Component;
                            if (held == null) continue;
                            ScanItemForInstruments(held.name, held, f);
                        }
                    }
                }
                catch (Exception) { }
            }

            // A chronocompass satisfies both the chronometer and compass gates.
            if (f.ChronoCompass)
            {
                f.Chronometer = true;
                f.Compass = true;
            }

            _snap.HasChipLog = f.ChipLog;
            _snap.HasCompass = f.Compass;
            _snap.HasWindIndicator = f.WindIndicator;
            _snap.HasChronometer = f.Chronometer;
            _snap.HasChronoCompass = f.ChronoCompass;
            _snap.HasQuadrant = f.Quadrant;
            _snap.HasSextant = f.Sextant;
            _snap.HasBarometer = f.Barometer;
            _snap.HasThermometer = f.Thermometer;
            _snap.HasHygrometer = f.Hygrometer;
            _snap.HasInclinometer = f.Inclinometer;

            return itemsWeight;
        }
    }
}