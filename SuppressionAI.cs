// SuppressionAI v4 - Ravenfield BepInEx 5 plugin
// Bots now carry a 0-100 "suppression level" instead of an on/off flag.
//
//   0-39   : normal
//   40-49  : duck (crouch)
//   50-69  : duck + stop shooting
//   70-100 : duck + stop shooting + back away from the incoming fire
//
// The level rises when rounds snap past (closer = more), and decays every frame.
// It lives on the bot itself, so this costs far less CPU than scanning for bullets
// at high frequency.
//
// Hook points (verified against Assembly-CSharp.dll with Mono.Cecil):
//   AiActorController.GetWantsToCrouch()        -> bool
//   AiActorController.GetWantsToProne()         -> bool
//   AiActorController.WantsToFire()             -> bool
//   AiActorController.FindCoverTowards(Vector3)   (public)
//   AiActorController.FindCoverAwayFrom(Vector3)  (public)
//   AiActorController.InCover()                   (public)
//
// Build: see build.ps1 (csc.exe from .NET 4.0, C# 5 syntax - no ?. no interpolation)

using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SuppressionAI
{
    [BepInPlugin("jiuli.ravenfield.suppressionai", "Suppression AI", "4.0.0")]
    public class SuppressionPlugin : BaseUnityPlugin
    {
        internal static ConfigEntry<bool> Enabled;

        internal static ConfigEntry<float> Radius;      // lateral miss distance that counts as suppression (m)
        internal static ConfigEntry<float> MaxRange;    // ignore projectiles farther than this (m)
        internal static ConfigEntry<float> ScanInterval;

        internal static ConfigEntry<float> GainPerRound;   // level added when a round snaps past at point-blank
        internal static ConfigEntry<float> DecayPerSecond; // level lost per second

        internal static ConfigEntry<float> CrouchThreshold;  // 40
        internal static ConfigEntry<float> HoldFireThreshold; // 50
        internal static ConfigEntry<float> RetreatThreshold;  // 70

        internal static ConfigEntry<float> ProneChance;      // chance to go prone once above HoldFire
        internal static ConfigEntry<bool> SeekCover;
        internal static ConfigEntry<float> CoverCooldown;

        // AI accuracy: Ravenfield's bots are pinpoint - one burst at range kills you.
        // Multiply the spread that AI-fired weapons resolve to, so sustained fire walks off target.
        internal static ConfigEntry<bool> NerfAISpread;
        internal static ConfigEntry<float> AISpreadMultiplier;   // 1 = vanilla, 2 = twice as wide
        internal static ConfigEntry<float> SuppressedSpreadBonus; // extra multiplier while the AI is suppressed

        // Mounted-gun sweeping: bots on fixed machine guns should hose an area down,
        // not tap-fire one pixel. We nudge their aim point sideways while they fire.
        internal static ConfigEntry<bool> MountedSweep;
        internal static ConfigEntry<float> SweepInterval;   // seconds between aim-point jumps
        internal static ConfigEntry<float> SweepAngle;      // max sideways offset in degrees
        internal static ConfigEntry<float> SweepChance;     // chance to start sweeping when firing

        // Watching a squadmate drop adds to the level too - being near death is itself suppressive.
        internal static ConfigEntry<bool> DeathShock;
        internal static ConfigEntry<float> DeathShockRadius;   // metres
        internal static ConfigEntry<float> DeathShockAmount;   // level added at ground zero

        // Nudge spare bots onto idle fixed guns. Fixed guns are Vehicles in this engine,
        // so GotoAndEnterVehicle works on them.
        internal static ConfigEntry<bool> ManGuns;
        internal static ConfigEntry<float> ManGunsInterval;  // seconds between attempts
        internal static ConfigEntry<float> ManGunsRadius;    // how far to look for a candidate
        internal static ConfigEntry<int>  ManGunsPerWave;    // how many bots to send per attempt

        // Explosions and incoming vehicle fire are scarier than rifle rounds.
        internal static ConfigEntry<bool> BlastShock;
        internal static ConfigEntry<float> BlastRadius;      // metres
        internal static ConfigEntry<float> BlastAmount;      // level added at ground zero

        // Heavy vehicle guns (AA, tank coax, gunship door guns) are their own kind of terrifying.
        internal static ConfigEntry<bool> VehicleFireShock;
        internal static ConfigEntry<float> VehicleFireRadius;
        internal static ConfigEntry<float> VehicleFireAmount;

        private void Awake()
        {
            Enabled = Config.Bind("General", "Enabled", true, "Master switch");

            Radius = Config.Bind("Detection", "Radius", 6.0f, "Lateral distance that counts as suppression (m)");
            MaxRange = Config.Bind("Detection", "MaxRange", 70.0f, "Projectiles farther than this are ignored (m)");
            ScanInterval = Config.Bind("Detection", "ScanInterval", 0.03f, "How often (s) to look for incoming rounds");

            GainPerRound = Config.Bind("Level", "GainPerRound", 9.0f, "Suppression added by one round at point-blank range");
            DecayPerSecond = Config.Bind("Level", "DecayPerSecond", 10.0f, "Suppression lost per second");

            CrouchThreshold = Config.Bind("Thresholds", "Crouch", 40.0f, "Level at which the bot ducks (0-100)");
            HoldFireThreshold = Config.Bind("Thresholds", "HoldFire", 50.0f, "Level at which the bot stops shooting (0-100)");
            RetreatThreshold = Config.Bind("Thresholds", "Retreat", 70.0f, "Level at which the bot backs away from the fire (0-100)");

            ProneChance = Config.Bind("Behaviour", "ProneChance", 0.7f, "Chance to go prone once above HoldFire (0-1)");
            SeekCover = Config.Bind("Behaviour", "SeekCover", true, "Also try to find cover while pinned");
            CoverCooldown = Config.Bind("Behaviour", "CoverCooldown", 4.0f, "Min seconds between cover attempts");

            NerfAISpread = Config.Bind("Accuracy", "NerfAISpread", true, "Widen the spread of AI-fired weapons");
            AISpreadMultiplier = Config.Bind("Accuracy", "AISpreadMultiplier", 2.2f, "AI spread multiplier (1 = vanilla)");
            SuppressedSpreadBonus = Config.Bind("Accuracy", "SuppressedSpreadBonus", 1.5f, "Extra spread multiplier while the shooter is suppressed");

            MountedSweep = Config.Bind("Sweep", "MountedSweep", true, "Bots on fixed machine guns sweep instead of tap-firing");
            SweepInterval = Config.Bind("Sweep", "SweepInterval", 0.35f, "Seconds between aim-point jumps");
            SweepAngle = Config.Bind("Sweep", "SweepAngle", 7.0f, "Max sideways offset in degrees");
            SweepChance = Config.Bind("Sweep", "SweepChance", 0.75f, "Chance to sweep when a mounted gun opens fire");

            DeathShock = Config.Bind("DeathShock", "DeathShock", true, "A squadmate dying nearby raises suppression on the bots around them");
            DeathShockRadius = Config.Bind("DeathShock", "DeathShockRadius", 12.0f, "Radius that feels the shock (m)");
            DeathShockAmount = Config.Bind("DeathShock", "DeathShockAmount", 45.0f, "Suppression added right next to the body (falls off with distance)");

            ManGuns = Config.Bind("ManGuns", "ManGuns", true, "Send idle bots to occupy empty fixed machine guns");
            ManGunsInterval = Config.Bind("ManGuns", "Interval", 4.0f, "Seconds between attempts");
            ManGunsRadius = Config.Bind("ManGuns", "Radius", 90.0f, "Search radius for guns and candidates (m)");
            ManGunsPerWave = Config.Bind("ManGuns", "PerWave", 1, "How many bots to send per attempt");

            BlastShock = Config.Bind("Blast", "BlastShock", true, "Explosions rattle nearby bots far more than bullets do");
            BlastRadius = Config.Bind("Blast", "Radius", 16.0f, "Blast suppression radius (m)");
            BlastAmount = Config.Bind("Blast", "Amount", 85.0f, "Suppression added at ground zero of a blast");

            VehicleFireShock = Config.Bind("VehicleFire", "VehicleFireShock", true, "Heavy vehicle guns suppress nearby bots");
            VehicleFireRadius = Config.Bind("VehicleFire", "Radius", 14.0f, "Radius around the firing vehicle's line of fire (m)");
            VehicleFireAmount = Config.Bind("VehicleFire", "Amount", 55.0f, "Suppression added when a heavy gun is firing past you");

            var harmony = new Harmony("jiuli.ravenfield.suppressionai");
            harmony.PatchAll(typeof(SuppressionPatch));

            Logger.LogInfo("Suppression AI v4.1 loaded (suppression level + AI spread nerf).");
        }
    }

    internal static class SuppressionState
    {
        private static readonly Dictionary<AiActorController, float> _level = new Dictionary<AiActorController, float>();
        private static readonly Dictionary<AiActorController, Vector3> _fireFrom = new Dictionary<AiActorController, Vector3>();
        private static readonly Dictionary<AiActorController, float> _nextCover = new Dictionary<AiActorController, float>();
        private static readonly List<AiActorController> _dead = new List<AiActorController>();

        internal static void Add(AiActorController ai, float amount, Vector3 fireFrom)
        {
            float cur;
            if (!_level.TryGetValue(ai, out cur)) cur = 0f;
            cur += amount;
            if (cur > 100f) cur = 100f;
            _level[ai] = cur;
            _fireFrom[ai] = fireFrom;
        }

        internal static void Decay(AiActorController ai, float dt)
        {
            float cur;
            if (!_level.TryGetValue(ai, out cur)) return;
            cur -= SuppressionPlugin.DecayPerSecond.Value * dt;
            if (cur <= 0f)
            {
                _level.Remove(ai);
                _fireFrom.Remove(ai);
                _nextCover.Remove(ai);
                return;
            }
            _level[ai] = cur;
        }

        internal static float Get(AiActorController ai)
        {
            float cur;
            if (_level.TryGetValue(ai, out cur)) return cur;
            return 0f;
        }

        internal static bool TryGetFireFrom(AiActorController ai, out Vector3 pos)
        {
            return _fireFrom.TryGetValue(ai, out pos);
        }

        internal static void Remove(AiActorController ai)
        {
            _level.Remove(ai);
            _fireFrom.Remove(ai);
            _nextCover.Remove(ai);
        }

        internal static IEnumerable<KeyValuePair<AiActorController, float>> Levels()
        {
            return _level;
        }

        // true means "go ahead and call a cover search now"
        internal static bool TryConsumeCoverSlot(AiActorController ai, float cooldown)
        {
            float next;
            if (_nextCover.TryGetValue(ai, out next) && Time.time < next) return false;
            _nextCover[ai] = Time.time + cooldown;
            return true;
        }
    }

    internal class SuppressionScanner : MonoBehaviour
    {
        private static SuppressionScanner _instance;
        private float _next;
        private readonly List<AiActorController> _pending = new List<AiActorController>();

        internal static void Ensure()
        {
            if (_instance != null) return;
            GameObject go = new GameObject("SuppressionAI_Scanner");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<SuppressionScanner>();
        }

        private void Update()
        {
            if (!SuppressionPlugin.Enabled.Value) return;

            // decay every frame - cheap, and this is what makes the level feel continuous
            float dt = Time.deltaTime;
            _pending.Clear();
            foreach (KeyValuePair<AiActorController, float> kv in SuppressionState.Levels())
            {
                AiActorController ai = kv.Key;
                if (ai == null || ai.actor == null || ai.actor.dead)
                {
                    _pending.Add(ai);
                    continue;
                }
                SuppressionState.Decay(ai, dt);
            }
            for (int i = 0; i < _pending.Count; i++)
            {
                SuppressionState.Remove(_pending[i]);
            }

            // bullet sweep at a fixed interval
            if (Time.time < _next) return;
            _next = Time.time + SuppressionPlugin.ScanInterval.Value;

            SweepState.ReleaseAllDead();
            SweepState.ReleaseIdle(1.2f);

            Projectile[] projectiles = UnityEngine.Object.FindObjectsOfType<Projectile>();
            if (projectiles == null || projectiles.Length == 0) return;

            AiActorController[] ais = UnityEngine.Object.FindObjectsOfType<AiActorController>();
            if (ais == null || ais.Length == 0) return;

            float radius = SuppressionPlugin.Radius.Value;
            float maxRange = SuppressionPlugin.MaxRange.Value;
            float gain = SuppressionPlugin.GainPerRound.Value;

            for (int a = 0; a < ais.Length; a++)
            {
                AiActorController ai = ais[a];
                if (ai == null) continue;
                if (ai.actor == null || ai.actor.dead) continue;

                Vector3 selfPos = ai.transform.position;
                float best = 0f;
                Vector3 from = Vector3.zero;

                for (int p = 0; p < projectiles.Length; p++)
                {
                    Projectile proj = projectiles[p];
                    if (proj == null) continue;

                    Vector3 bpos = proj.transform.position;
                    Vector3 toSelf = selfPos - bpos;
                    float dist = toSelf.magnitude;
                    if (dist > maxRange || dist < 0.5f) continue;

                    Vector3 vel = proj.velocity;
                    if (vel.sqrMagnitude < 1e-4f) continue;

                    if (Vector3.Dot(vel, toSelf) >= 0f) continue;

                    float lateral = Vector3.Cross(vel.normalized, toSelf).magnitude;
                    if (lateral > radius) continue;

                    // closer to the line of fire = more suppression
                    float closeness = 1f - (lateral / radius);
                    if (closeness > best)
                    {
                        best = closeness;
                        from = bpos;
                    }
                }

                if (best > 0f)
                {
                    SuppressionState.Add(ai, gain * best, from);
                }
            }
        }
    }

    // Widens the gun's cone of fire for AI shooters only.
    // GetCurrentSpreadMagnitude() = configuration.spread + followupSpreadMagnitude,
    // and GetCurrentSpreadMaxAngleRadians() derives the cone from it - so scaling here
    // is enough, no need to touch the weapon config itself.
    [HarmonyPatch(typeof(Weapon))]
    internal static class WeaponSpreadPatch
    {
        [HarmonyPostfix]
        [HarmonyPatch("GetCurrentSpreadMagnitude")]
        internal static void Postfix_SpreadMagnitude(Weapon __instance, ref float __result)
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (!SuppressionPlugin.NerfAISpread.Value) return;
            if (__instance == null || __result <= 0f) return;

            // leave the player alone
            if (!__instance.UserIsAI()) return;

            float mult = SuppressionPlugin.AISpreadMultiplier.Value;

            // userAI is private, so grab it through reflection once and cache the FieldInfo
            if (_userAIField == null)
            {
                _userAIField = AccessTools.Field(typeof(Weapon), "userAI");
            }
            AiActorController ai = null;
            if (_userAIField != null)
            {
                ai = _userAIField.GetValue(__instance) as AiActorController;
            }

            if (ai != null && SuppressionState.Get(ai) >= SuppressionPlugin.HoldFireThreshold.Value)
            {
                mult *= SuppressionPlugin.SuppressedSpreadBonus.Value;
            }

            __result *= mult;
        }

        private static System.Reflection.FieldInfo _userAIField;
    }

    // Fixed machine guns (MountedWeapon / MountedTurret) should hose an area down.
    // We call SetOverrideLookTarget on a dummy transform placed slightly off the target,
    // then move that transform every SweepInterval so the muzzle walks sideways.
    internal static class SweepState
    {
        private static readonly Dictionary<AiActorController, float> _nextMove = new Dictionary<AiActorController, float>();
        private static readonly Dictionary<AiActorController, Transform> _proxy = new Dictionary<AiActorController, Transform>();
        private static readonly List<AiActorController> _drop = new List<AiActorController>();

        internal static Transform GetProxy(AiActorController ai)
        {
            Transform t;
            if (_proxy.TryGetValue(ai, out t) && t != null) return t;
            GameObject go = new GameObject("SuppressionAI_SweepTarget");
            UnityEngine.Object.DontDestroyOnLoad(go);
            t = go.transform;
            _proxy[ai] = t;
            return t;
        }

        internal static bool ReadyToMove(AiActorController ai, float interval)
        {
            float next;
            if (_nextMove.TryGetValue(ai, out next) && Time.time < next) return false;
            _nextMove[ai] = Time.time + interval;
            return true;
        }

        internal static void MoveProxy(AiActorController ai, Vector3 aimPoint, float angleDeg)
        {
            Transform t = GetProxy(ai);

            // Sweep sideways only. Adding pitch here makes the muzzle walk up and down,
            // which reads as "aiming at the sky and the ground", not as hosing a line.
            float yaw = UnityEngine.Random.Range(-angleDeg, angleDeg);
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

            t.position = aimPoint + rot * Vector3.forward * 12f;
        }

        internal static void Release(AiActorController ai)
        {
            Transform t;
            if (_proxy.TryGetValue(ai, out t))
            {
                if (t != null) UnityEngine.Object.Destroy(t.gameObject);
                _proxy.Remove(ai);
            }
            _nextMove.Remove(ai);
        }

        internal static void ReleaseAllDead()
        {
            _drop.Clear();
            foreach (KeyValuePair<AiActorController, Transform> kv in _proxy)
            {
                if (kv.Key == null || kv.Key.actor == null || kv.Key.actor.dead) _drop.Add(kv.Key);
            }
            for (int i = 0; i < _drop.Count; i++) Release(_drop[i]);
        }

        // A bot that stops firing must get its aim back, otherwise it stares at the proxy forever.
        private static readonly Dictionary<AiActorController, float> _lastFire = new Dictionary<AiActorController, float>();

        internal static void NoteFire(AiActorController ai)
        {
            _lastFire[ai] = Time.time;
        }

        internal static void ReleaseIdle(float idleSeconds)
        {
            _drop.Clear();
            float now = Time.time;
            foreach (KeyValuePair<AiActorController, float> kv in _lastFire)
            {
                if (now - kv.Value > idleSeconds) _drop.Add(kv.Key);
            }
            for (int i = 0; i < _drop.Count; i++)
            {
                AiActorController ai = _drop[i];
                if (ai != null) ai.CancelOverrideLookTarget();
                Release(ai);
                _lastFire.Remove(ai);
            }
        }
    }

    [HarmonyPatch(typeof(MountedWeapon))]
    internal static class MountedSweepPatch
    {
        private static System.Reflection.FieldInfo _userAIField;

        [HarmonyPostfix]
        [HarmonyPatch("OnWeaponFire")]
        internal static void Postfix_MountedFire(Weapon __instance)
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (!SuppressionPlugin.MountedSweep.Value) return;
            if (__instance == null) return;

            if (_userAIField == null) _userAIField = AccessTools.Field(typeof(Weapon), "userAI");
            if (_userAIField == null) return;
            AiActorController ai = _userAIField.GetValue(__instance) as AiActorController;
            if (ai == null) return;
            if (ai.actor == null || ai.actor.dead) return;

            SweepState.ReleaseAllDead();

            if (!SweepState.ReadyToMove(ai, SuppressionPlugin.SweepInterval.Value)) return;

            Actor target = ai.GetTarget();
            if (target == null) return;

            // not every bot has to hose - some keep aiming properly
            if (UnityEngine.Random.value > SuppressionPlugin.SweepChance.Value) return;

            Vector3 aim = target.transform.position;
            float angle = SuppressionPlugin.SweepAngle.Value;

            // the more pinned the shooter is, the wider it sprays
            float level = SuppressionState.Get(ai);
            if (level >= SuppressionPlugin.HoldFireThreshold.Value) angle *= 1.6f;

            SweepState.MoveProxy(ai, aim, angle);
            ai.SetOverrideLookTarget(SweepState.GetProxy(ai));
            SweepState.NoteFire(ai);

            // A heavy gun firing past you is its own kind of frightening - rattle the
            // bots standing near the line of fire, not just the ones being aimed at.
            if (SuppressionPlugin.VehicleFireShock.Value)
            {
                float vRadius = SuppressionPlugin.VehicleFireRadius.Value;
                float vAmount = SuppressionPlugin.VehicleFireAmount.Value;
                Vector3 muzzle = __instance.transform.position;
                Vector3 dir = (aim - muzzle);
                if (dir.sqrMagnitude > 0.01f) dir = dir.normalized;

                AiActorController[] all = UnityEngine.Object.FindObjectsOfType<AiActorController>();
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        AiActorController other = all[i];
                        if (other == null || other == ai) continue;
                        if (other.actor == null || other.actor.dead) continue;

                        Vector3 toOther = other.transform.position - muzzle;
                        float along = Vector3.Dot(toOther, dir);
                        if (along <= 0f || along > 60f) continue;

                        float lateral = Vector3.Cross(dir, toOther).magnitude;
                        if (lateral > vRadius) continue;

                        float factor = 1f - (lateral / vRadius);
                        SuppressionState.Add(other, vAmount * factor, muzzle);
                    }
                }
            }
        }
    }

    // A bot going down rattles the ones standing next to it.
    // Die() is public on AiActorController, so a postfix is enough.
    [HarmonyPatch(typeof(AiActorController))]
    internal static class DeathShockPatch
    {
        [HarmonyPostfix]
        [HarmonyPatch("Die")]
        internal static void Postfix_Die(AiActorController __instance)
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (!SuppressionPlugin.DeathShock.Value) return;
            if (__instance == null) return;

            Vector3 pos = __instance.transform.position;
            float radius = SuppressionPlugin.DeathShockRadius.Value;
            float amount = SuppressionPlugin.DeathShockAmount.Value;

            AiActorController[] ais = UnityEngine.Object.FindObjectsOfType<AiActorController>();
            if (ais == null) return;

            for (int i = 0; i < ais.Length; i++)
            {
                AiActorController other = ais[i];
                if (other == null || other == __instance) continue;
                if (other.actor == null || other.actor.dead) continue;

                float d = Vector3.Distance(other.transform.position, pos);
                if (d > radius) continue;

                // linear falloff: right next to the body hurts, the edge of the radius barely registers
                float factor = 1f - (d / radius);
                SuppressionState.Add(other, amount * factor, pos);
            }
        }
    }

    // Fixed machine guns are Vehicles here, so a spare bot can be told to go man one.
    // Kept deliberately gentle: one bot every few seconds, only when a gun is actually empty.
    internal class GunManningTick : MonoBehaviour
    {
        private static GunManningTick _instance;
        private float _next;

        internal static void Ensure()
        {
            if (_instance != null) return;
            GameObject go = new GameObject("SuppressionAI_GunManning");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<GunManningTick>();
        }

        private void Update()
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (!SuppressionPlugin.ManGuns.Value) return;
            if (Time.time < _next) return;
            _next = Time.time + SuppressionPlugin.ManGunsInterval.Value;

            MountedWeapon[] guns = UnityEngine.Object.FindObjectsOfType<MountedWeapon>();
            if (guns == null || guns.Length == 0) return;

            float radius = SuppressionPlugin.ManGunsRadius.Value;
            int budget = SuppressionPlugin.ManGunsPerWave.Value;

            for (int g = 0; g < guns.Length && budget > 0; g++)
            {
                MountedWeapon gun = guns[g];
                if (gun == null) continue;

                Vehicle vehicle = gun.GetComponentInParent<Vehicle>();
                if (vehicle == null) continue;
                if (vehicle.EmptySeats() <= 0) continue;
                if (!vehicle.AiShouldEnter()) continue;

                // is somebody already walking to it?
                Weapon w = gun as Weapon;
                if (w != null)
                {
                    System.Reflection.FieldInfo f = _userAIField != null ? _userAIField : (_userAIField = AccessTools.Field(typeof(Weapon), "userAI"));
                    if (f != null && f.GetValue(w) != null) continue;
                }

                AiActorController candidate = FindIdleBotNear(vehicle.transform.position, radius);
                if (candidate == null) continue;

                try
                {
                    candidate.GotoAndEnterVehicle(vehicle, false);
                    budget--;
                }
                catch { }
            }
        }

        private static System.Reflection.FieldInfo _userAIField;

        private static AiActorController FindIdleBotNear(Vector3 pos, float radius)
        {
            AiActorController[] ais = UnityEngine.Object.FindObjectsOfType<AiActorController>();
            if (ais == null || ais.Length == 0) return null;

            AiActorController best = null;
            float bestDist = radius;

            for (int i = 0; i < ais.Length; i++)
            {
                AiActorController ai = ais[i];
                if (ai == null || ai.actor == null || ai.actor.dead) continue;
                if (ai.IsEnteringVehicle()) continue;
                if (ai.HasTargetVehicle()) continue;

                float d = Vector3.Distance(ai.transform.position, pos);
                if (d > radius) continue;
                if (d < bestDist) { bestDist = d; best = ai; }
            }
            return best;
        }
    }

    // Artillery and grenades should scare bots far more than rifle fire does.
    // Explode() is private on ExplodingProjectile, but Harmony doesn't care about access.
    [HarmonyPatch(typeof(ExplodingProjectile))]
    internal static class BlastShockPatch
    {
        [HarmonyPostfix]
        [HarmonyPatch("Explode")]
        internal static void Postfix_Explode(ExplodingProjectile __instance)
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (!SuppressionPlugin.BlastShock.Value) return;
            if (__instance == null) return;

            Vector3 pos = __instance.transform.position;
            float radius = SuppressionPlugin.BlastRadius.Value;
            float amount = SuppressionPlugin.BlastAmount.Value;

            AiActorController[] ais = UnityEngine.Object.FindObjectsOfType<AiActorController>();
            if (ais == null) return;

            for (int i = 0; i < ais.Length; i++)
            {
                AiActorController ai = ais[i];
                if (ai == null || ai.actor == null || ai.actor.dead) continue;

                float d = Vector3.Distance(ai.transform.position, pos);
                if (d > radius) continue;

                // louder falloff than death shock: a blast either shakes you or it doesn't
                float t = d / radius;
                float factor = 1f - t;
                factor *= factor;
                SuppressionState.Add(ai, amount * factor, pos);
            }
        }
    }

    [HarmonyPatch(typeof(AiActorController))]
    internal static class SuppressionPatch
    {
        private static bool _scannerReady;

        private static void EnsureScanner()
        {
            if (_scannerReady) return;
            _scannerReady = true;
            SuppressionScanner.Ensure();
            GunManningTick.Ensure();
        }

        private static float LevelOf(AiActorController ai)
        {
            EnsureScanner();
            return SuppressionState.Get(ai);
        }

        [HarmonyPostfix]
        [HarmonyPatch("GetWantsToCrouch")]
        internal static void Postfix_Crouch(AiActorController __instance, ref bool __result)
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (__instance == null) return;
            float level = LevelOf(__instance);
            if (level < SuppressionPlugin.CrouchThreshold.Value) return;

            __result = true;

            // once properly pinned, a share of them dive flat instead of just crouching
            if (level >= SuppressionPlugin.HoldFireThreshold.Value)
            {
                Actor actor = __instance.actor;
                if (actor != null && !actor.dead && actor.stance != Actor.Stance.Prone)
                {
                    if (UnityEngine.Random.value < SuppressionPlugin.ProneChance.Value * 0.25f)
                    {
                        __instance.Prone();
                    }
                }
            }

            // high level: also look for somewhere to go
            if (level >= SuppressionPlugin.CrouchThreshold.Value && SuppressionPlugin.SeekCover.Value)
            {
                if (SuppressionState.TryConsumeCoverSlot(__instance, SuppressionPlugin.CoverCooldown.Value))
                {
                    try
                    {
                        Vector3 fireFrom;
                        if (level >= SuppressionPlugin.RetreatThreshold.Value && SuppressionState.TryGetFireFrom(__instance, out fireFrom))
                        {
                            if (!__instance.InCover()) __instance.FindCoverAwayFrom(fireFrom);
                        }
                        else
                        {
                            Vector3 dir;
                            if (SuppressionState.TryGetFireFrom(__instance, out dir) && !__instance.InCover())
                            {
                                __instance.FindCoverTowards(dir);
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("GetWantsToProne")]
        internal static void Postfix_Prone(AiActorController __instance, ref bool __result)
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (__instance == null || __result) return;
            if (LevelOf(__instance) < SuppressionPlugin.HoldFireThreshold.Value) return;

            Actor actor = __instance.actor;
            if (actor != null && !actor.dead && actor.stance == Actor.Stance.Prone)
            {
                __result = true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("WantsToFire")]
        internal static void Postfix_WantsToFire(AiActorController __instance, ref bool __result)
        {
            if (!SuppressionPlugin.Enabled.Value) return;
            if (__instance == null || !__result) return;
            if (LevelOf(__instance) < SuppressionPlugin.HoldFireThreshold.Value) return;

            Actor actor = __instance.actor;
            if (actor != null && !actor.dead) __result = false;
        }
    }
}
