using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace BackpacksVRFix
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency("org.bepinex.plugins.backpacks", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("org.bepinex.plugins.valheimvrmod", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class BackpacksVRFixPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "Avo.BackpacksVRFix";
        public const string PluginName = "Backpacks VR Fix";
        public const string PluginVersion = "1.0.1";

        internal static BackpacksVRFixPlugin Instance;
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> EnableFix;
        internal static ConfigEntry<bool> DebugLogging;

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            EnableFix = Config.Bind("General", "Enable Fix", true, "Keep ValheimVR's inventory wrist attachment active when Backpacks opens its fake backpack container.");
            DebugLogging = Config.Bind("General", "Debug Logging", false, "Enable extra diagnostic logging.");

            if (!EnableFix.Value)
            {
                return;
            }

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll();
            Log.LogInfo("BackpacksVRFix loaded");
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
        }

        internal static void Debug(string message)
        {
            if (DebugLogging?.Value == true)
            {
                Log?.LogInfo(message);
            }
        }
    }

    [HarmonyPatch]
    internal static class KeepBackpackInventoryOnWristPatch
    {
        private static Type _customContainerType;
        private static FieldInfo _openContainerField;
        private static Type _vhvrConfigType;
        private static MethodInfo _attachInventoryToHandMethod;
        private static MethodInfo _useVrControlsMethod;
        private static FieldInfo _playerInCraftingStationField;
        private static bool _cached;

        static MethodBase TargetMethod()
        {
            return AccessTools.Method("ValheimVRMod.VRCore.UI.VRGUI:shouldInstantlyDetachPanelFromHand");
        }

        static void Postfix(ref bool __result)
        {
            try
            {
                if (!BackpacksVRFixPlugin.EnableFix.Value || !__result)
                {
                    return;
                }

                if (!IsBackpacksFakeContainerOpen())
                {
                    return;
                }

                if (!InventoryGui.IsVisible() || InventoryGui.instance == null)
                {
                    return;
                }

                if (!CallBool(_attachInventoryToHandMethod, defaultValue: true) || !CallBool(_useVrControlsMethod, defaultValue: true))
                {
                    return;
                }

                Player player = Player.m_localPlayer;
                if (player == null || IsPlayerInCraftingStation(player) || player.IsAttachedToShip())
                {
                    return;
                }

                // Backpacks presents the backpack as a fake container by patching InventoryGui.IsContainerOpen().
                // VHVR treats all containers as non-wrist UI and detaches. For a backpack opened from the player's
                // inventory, keep the inventory panel eligible for wrist attachment.
                __result = false;
                BackpacksVRFixPlugin.Debug("Prevented VHVR wrist inventory detach for Backpacks fake container");
            }
            catch (Exception ex)
            {
                BackpacksVRFixPlugin.Log?.LogError("BackpacksVRFix patch error: " + ex);
            }
        }

        private static bool IsBackpacksFakeContainerOpen()
        {
            CacheReflection();
            return _openContainerField?.GetValue(null) != null;
        }

        private static void CacheReflection()
        {
            if (_cached)
            {
                return;
            }

            _cached = true;
            _customContainerType = AccessTools.TypeByName("Backpacks.CustomContainer");
            _openContainerField = AccessTools.Field(_customContainerType, "OpenContainer");

            _vhvrConfigType = AccessTools.TypeByName("ValheimVRMod.Utilities.VHVRConfig");
            _attachInventoryToHandMethod = AccessTools.Method(_vhvrConfigType, "AttachInventoryToHand");
            _useVrControlsMethod = AccessTools.Method(_vhvrConfigType, "UseVrControls");
            _playerInCraftingStationField = AccessTools.Field(typeof(Player), "m_inCraftingStation");

            BackpacksVRFixPlugin.Debug(
                "Reflection cache: CustomContainer=" + (_customContainerType != null) +
                ", OpenContainer=" + (_openContainerField != null) +
                ", Player.m_inCraftingStation=" + (_playerInCraftingStationField != null) +
                ", VHVRConfig=" + (_vhvrConfigType != null));
        }

        private static bool IsPlayerInCraftingStation(Player player)
        {
            CacheReflection();
            try
            {
                object value = _playerInCraftingStationField?.GetValue(player);
                return value is bool b && b;
            }
            catch
            {
                // If the private field cannot be read, do not crash VHVR's render/update loop.
                return false;
            }
        }

        private static bool CallBool(MethodInfo method, bool defaultValue)
        {
            if (method == null)
            {
                return defaultValue;
            }

            object value = method.Invoke(null, Array.Empty<object>());
            return value is bool boolValue ? boolValue : defaultValue;
        }
    }
}
