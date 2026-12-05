using HarmonyLib;
using oomtm450PuckMod_BetterGoalTriggers.SystemFunc;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace oomtm450PuckMod_BetterGoalTriggers {
    /// <summary>
    /// Class containing the main code for the BetterGoalTriggers patch.
    /// </summary>
    public class BetterGoalTriggers : IPuckPlugin {
        #region Constants
        /// <summary>
        /// Const string, version of the mod.
        /// </summary>
        private const string MOD_VERSION = "1.2.0";

        private const float BASE_GAME_GOAL_TRIGGER_X_SCALE = 1.08f;
        private const float BASE_GAME_GOAL_TRIGGER_Y_SCALE = 1.08f;
        private const float BASE_GAME_GOAL_TRIGGER_Z_SCALE = 0.96f;

        private const float OFFSET_Z_FOR_EACH_M05_PUCK_SCALE = -0.0225f;

        /// <summary>
        /// Const string, name of the goal trigger that is added on the ground of the goals.
        /// </summary>
        private const string GROUND_GOAL_TRIGGER_NAME = "Goal Trigger Ground";
        #endregion

        #region Fields/Properties
        /// <summary>
        /// Harmony, harmony instance to patch the Puck's code.
        /// </summary>
        private static readonly Harmony _harmony = new Harmony(Constants.MOD_NAME);

        internal static Configs.ServerConfig ServerConfig = new Configs.ServerConfig();

        /// <summary>
        /// EventListener, listener used to subscribe to the game's events.
        /// </summary>
        private static readonly EventListener _eventListener = new EventListener();

        private static Vector3 _scale = new Vector3(1.0319f, 1f, 1.0319f);

        private static Vector3 _offset = new Vector3(0, 0, 0);

        private static Vector3 _scaleGroundTrigger = Vector3.one;

        private static Vector3 _offsetGroundTrigger = new Vector3(0, -0.6574f, -0.73f);

        private static Vector3 _offsetGroundTriggerPuckScale = new Vector3(0, 0, 0);

        private static DateTime _lastTime_Server_OnPuckEnterGoal_WasCalled = DateTime.MinValue;

        /// <summary>
        /// List of BetteredGoal, goals that currently have their triggers bettered.
        /// </summary>
        private static readonly List<BetteredGoal> _betteredGoals = new List<BetteredGoal>();
        #endregion

        /// <summary>
        /// Class containing what has been changed on a goal, to be able to revert it.
        /// </summary>
        private class BetteredGoal {
            internal Goal Goal;

            internal Transform GoalTrigger;

            internal Vector3 OriginalGoalTriggerScale;

            internal Vector3 OriginalGoalTriggerPosition;

            internal GameObject GroundGoalTrigger;
        }

        /// <summary>
        /// Class that patches the Server_ReportPuckEntered event from Goal.
        /// </summary>
        [HarmonyPatch(typeof(Goal), nameof(Goal.Server_ReportPuckEntered))]
        public class Goal_Server_ReportPuckEntered_Patch {
            [HarmonyPrefix]
            public static bool Prefix(Puck puck) {
                GamePhase phase = GlobalStateManager.GameState.Phase;
                if (phase != GamePhase.Play) {
                    if (phase == GamePhase.RedScore || phase == GamePhase.BlueScore)
                        return false;

                    return true;
                }

                try {
                    DateTime now = DateTime.UtcNow;

                    if ((now - _lastTime_Server_OnPuckEnterGoal_WasCalled).TotalMilliseconds < 1000)
                        return false;

                    _lastTime_Server_OnPuckEnterGoal_WasCalled = now;
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(Goal_Server_ReportPuckEntered_Patch)} Prefix().\n{ex}", ServerConfig);
                }

                return true;
            }
        }

        /// <summary>
        /// Method called when a client has connected (joined a server) on the server-side.
        /// Used to set server-sided stuff after the game has loaded.
        /// </summary>
        /// <param name="message">ClientConnectedToServer, content of the event.</param>
        public static void Event_Server_OnClientConnectedToServer(ClientConnectedToServer message) {
            try {
                BetterGoalTriggersFunc();
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_Server_OnClientConnectedToServer)}.\n{ex}", ServerConfig);
            }
        }

        /// <summary>
        /// Method called when the local client has connected (joined a server) on the client-side.
        /// </summary>
        /// <param name="message">ClientConnected, content of the event.</param>
        public static void Event_Client_OnClientConnected(ClientConnected message) {
            try {
                BetterGoalTriggersFunc();
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_Client_OnClientConnected)}.\n{ex}", ServerConfig);
            }
        }

        /// <summary>
        /// Method called when a level has spawned.
        /// Used to better the goal triggers of a level that was loaded after the clients have connected.
        /// </summary>
        /// <param name="message">LevelSpawned, content of the event.</param>
        public static void Event_Everyone_OnLevelSpawned(LevelSpawned message) {
            try {
                BetterGoalTriggersFunc();
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_Everyone_OnLevelSpawned)}.\n{ex}", ServerConfig);
            }
        }

        /// <summary>
        /// Method called when a puck has spawned.
        /// Used to adjust the ground goal triggers to the scale of the puck.
        /// </summary>
        /// <param name="message">PuckSpawned, content of the event.</param>
        public static void Event_Everyone_OnPuckSpawned(PuckSpawned message) {
            try {
                if (message.Puck == null || message.Puck.IsReplay)
                    return;

                UpdateGroundGoalTriggersPosition();
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_Everyone_OnPuckSpawned)}.\n{ex}", ServerConfig);
            }
        }

        private static void BetterGoalTriggersFunc() {
            // Forget the goals that were destroyed with their level.
            _betteredGoals.RemoveAll(x => x.Goal == null || x.GoalTrigger == null);

            foreach (Goal goal in UnityEngine.Object.FindObjectsByType<Goal>()) {
                if (_betteredGoals.Exists(x => x.Goal == goal))
                    continue;

                BetterGoalTriggerFunc(goal);
            }

            UpdateGroundGoalTriggersPosition();
        }

        private static void BetterGoalTriggerFunc(Goal goal) {
            try {
                // A ground goal trigger that is being destroyed (reverted in the same frame) must not be used as the goal trigger.
                Transform goalTrigger = null;
                foreach (GoalTrigger goalTriggerComponent in goal.GetComponentsInChildren<GoalTrigger>()) {
                    if (goalTriggerComponent.gameObject.name != GROUND_GOAL_TRIGGER_NAME) {
                        goalTrigger = goalTriggerComponent.transform;
                        break;
                    }
                }

                if (goalTrigger == null) {
                    Logging.LogError($"No goal trigger found for the {goal.Team} goal.", ServerConfig);
                    return;
                }

                Logging.Log($"Applying better goal triggers to the {goal.Team} goal.", ServerConfig);

                // Keep track of the goal before changing it, so that it is never bettered twice and can always be reverted.
                Vector3 originalGoalTriggerScale = goalTrigger.localScale;
                BetteredGoal betteredGoal = new BetteredGoal {
                    Goal = goal,
                    GoalTrigger = goalTrigger,
                    OriginalGoalTriggerScale = originalGoalTriggerScale,
                    OriginalGoalTriggerPosition = goalTrigger.localPosition,
                };
                _betteredGoals.Add(betteredGoal);

                // Resize current goal trigger.
                goalTrigger.localScale = new Vector3(goalTrigger.localScale.x * _scale.x, goalTrigger.localScale.y * _scale.y, goalTrigger.localScale.z * _scale.z);
                goalTrigger.localPosition = new Vector3(goalTrigger.localPosition.x + _offset.x, goalTrigger.localPosition.y + _offset.y, goalTrigger.localPosition.z + _offset.z);

                // Add a new goal trigger on the ground.
                GameObject groundGoalTrigger = UnityEngine.Object.Instantiate(goalTrigger.gameObject);
                betteredGoal.GroundGoalTrigger = groundGoalTrigger;
                groundGoalTrigger.name = GROUND_GOAL_TRIGGER_NAME;
                groundGoalTrigger.transform.SetParent(goalTrigger.parent);
                groundGoalTrigger.transform.position = new Vector3(goalTrigger.transform.position.x, goalTrigger.transform.position.y + 1.45f, goalTrigger.transform.position.z);
                if (goal.Team == PlayerTeam.Red)
                    groundGoalTrigger.transform.rotation = Quaternion.Euler(90, 180, 0);
                else
                    groundGoalTrigger.transform.rotation = Quaternion.Euler(90, 0, 0);
                groundGoalTrigger.transform.localScale = new Vector3((((originalGoalTriggerScale.x - BASE_GAME_GOAL_TRIGGER_X_SCALE) * 0.873f) + 0.873f) * _scaleGroundTrigger.x, (((originalGoalTriggerScale.y - BASE_GAME_GOAL_TRIGGER_Y_SCALE) * 0.712f) + 0.712f) * _scaleGroundTrigger.y, (((originalGoalTriggerScale.z - BASE_GAME_GOAL_TRIGGER_Z_SCALE) * 1f) + 1f) * _scaleGroundTrigger.z);
                groundGoalTrigger.transform.localPosition = new Vector3(_offsetGroundTrigger.x + _offsetGroundTriggerPuckScale.x, _offsetGroundTrigger.y + _offsetGroundTriggerPuckScale.y, _offsetGroundTrigger.z + _offsetGroundTriggerPuckScale.z);

                /*// Add visual for ground trigger.
                MeshFilter meshFilter = null;
                try {
                    meshFilter = groundGoalTrigger.GetComponent<MeshFilter>();
                    if (meshFilter == null)
                        meshFilter = groundGoalTrigger.AddComponent<MeshFilter>();
                }
                catch (Exception ex) {
                    Logging.LogError($"1 : {ex}", ServerConfig);
                }

                MeshRenderer meshRenderer = null;
                try {
                    meshRenderer = groundGoalTrigger.GetComponent<MeshRenderer>();
                    if (meshRenderer == null)
                        meshRenderer = groundGoalTrigger.AddComponent<MeshRenderer>();
                }
                catch (Exception ex) {
                    Logging.LogError($"2 : {ex}", ServerConfig);
                }

                try {
                    MeshCollider meshCollider = groundGoalTrigger.GetComponent<MeshCollider>();
                    if (meshCollider == null)
                        Logging.LogError("meshCollider.sharedMesh is null !!!!!!!!!!", ServerConfig);
                    if (meshCollider.sharedMesh != null) {
                        // Duplicate or share the mesh data with the MeshFilter
                        meshFilter.sharedMesh = meshCollider.sharedMesh;
                    }
                    else
                        Logging.LogError("meshCollider.sharedMesh is null !!!!!!!!!!", ServerConfig);

                    // 3. Assign a default built-in material so it is visible
                    Shader testShader = Shader.Find("Universal Render Pipeline/Lit");
                    if (testShader == null)
                        testShader = Shader.Find("HDRP/Lit");
                    if (testShader == null)
                        Logging.LogError($"{nameof(testShader)} is null !!!!!!!!!!", ServerConfig);
                    meshRenderer.material = new Material(testShader);
                }
                catch (Exception ex) {
                    Logging.LogError($"3 : {ex}", ServerConfig);
                }

                // Add visual for normal goal trigger.
                meshFilter = null;
                try {
                    meshFilter = goalTrigger.gameObject.GetComponent<MeshFilter>();
                    if (meshFilter == null)
                        meshFilter = goalTrigger.gameObject.AddComponent<MeshFilter>();
                }
                catch (Exception ex) {
                    Logging.LogError($"1 : {ex}", ServerConfig);
                }

                meshRenderer = null;
                try {
                    meshRenderer = goalTrigger.gameObject.GetComponent<MeshRenderer>();
                    if (meshRenderer == null)
                        meshRenderer = goalTrigger.gameObject.AddComponent<MeshRenderer>();
                }
                catch (Exception ex) {
                    Logging.LogError($"2 : {ex}", ServerConfig);
                }

                try {
                    MeshCollider meshCollider = goalTrigger.gameObject.GetComponent<MeshCollider>();
                    if (meshCollider == null)
                        Logging.LogError("meshCollider.sharedMesh is null !!!!!!!!!!", ServerConfig);
                    if (meshCollider.sharedMesh != null) {
                        // Duplicate or share the mesh data with the MeshFilter
                        meshFilter.sharedMesh = meshCollider.sharedMesh;
                    }
                    else
                        Logging.LogError("meshCollider.sharedMesh is null !!!!!!!!!!", ServerConfig);

                    // 3. Assign a default built-in material so it is visible
                    Shader testShader = Shader.Find("Universal Render Pipeline/Lit");
                    if (testShader == null)
                        testShader = Shader.Find("HDRP/Lit");
                    if (testShader == null)
                        Logging.LogError($"{nameof(testShader)} is null !!!!!!!!!!", ServerConfig);
                    meshRenderer.material = new Material(testShader);
                }
                catch (Exception ex) {
                    Logging.LogError($"3 : {ex}", ServerConfig);
                }*/
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(BetterGoalTriggerFunc)}.\n{ex}", ServerConfig);
            }
        }

        /// <summary>
        /// Method that adjusts the position of the ground goal triggers to the scale of the current puck.
        /// </summary>
        private static void UpdateGroundGoalTriggersPosition() {
            Puck puck = PuckRegistry.GetPuck();
            if (puck == null || !puck)
                _offsetGroundTriggerPuckScale = Vector3.zero;
            else
                _offsetGroundTriggerPuckScale = new Vector3(0, 0, ((1 - ((puck.transform.localScale.x + puck.transform.localScale.z) / 2f)) * 20f) * OFFSET_Z_FOR_EACH_M05_PUCK_SCALE);

            Vector3 groundGoalTriggerPosition = new Vector3(_offsetGroundTrigger.x + _offsetGroundTriggerPuckScale.x, _offsetGroundTrigger.y + _offsetGroundTriggerPuckScale.y, _offsetGroundTrigger.z + _offsetGroundTriggerPuckScale.z);

            foreach (BetteredGoal betteredGoal in _betteredGoals) {
                if (betteredGoal.GroundGoalTrigger != null && betteredGoal.GroundGoalTrigger.transform.localPosition != groundGoalTriggerPosition)
                    betteredGoal.GroundGoalTrigger.transform.localPosition = groundGoalTriggerPosition;
            }
        }

        private static void RevertBetterGoalTriggers() {
            try {
                if (_betteredGoals.Count == 0)
                    return;

                Logging.Log("Reverting better goal triggers.", ServerConfig);

                foreach (BetteredGoal betteredGoal in _betteredGoals) {
                    // The goal may have been destroyed with its level.
                    if (betteredGoal.GoalTrigger != null) {
                        betteredGoal.GoalTrigger.localScale = betteredGoal.OriginalGoalTriggerScale;
                        betteredGoal.GoalTrigger.localPosition = betteredGoal.OriginalGoalTriggerPosition;
                    }

                    if (betteredGoal.GroundGoalTrigger != null)
                        GameObject.Destroy(betteredGoal.GroundGoalTrigger);
                }

                _betteredGoals.Clear();
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(RevertBetterGoalTriggers)}.\n{ex}", ServerConfig);
            }
        }

        /// <summary>
        /// Method called when the CompetitiveAdjustments mod has synced the arena.
        /// Used to reapply the better goal triggers to the adjusted goals.
        /// </summary>
        /// <param name="message">Dictionary of string and object, content of the event.</param>
        private static void Event_CompetitiveAdjustments_OnArenaSync(Dictionary<string, object> message) {
            try {
                RevertBetterGoalTriggers();
                BetterGoalTriggersFunc();
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_CompetitiveAdjustments_OnArenaSync)}.\n{ex}", ServerConfig);
            }
        }

        /*/// <summary>
        /// Class that patches the Client_SendChatMessage event from ChatManager.
        /// </summary>
        [HarmonyPatch(typeof(ChatManager), nameof(ChatManager.Client_SendChatMessage))]
        public class ChatManager_Client_SendChatMessage_Patch {
            [HarmonyPostfix]
            public static void Postfix(string content, bool isQuickChat, bool isTeamChat) {
                try {
                    if (content.StartsWith(@"/scalex")) {
                        content = content.Replace(@"/scalex", "").Trim();

                        if (!float.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out float x))
                            return;

                        _scale = new Vector3(x, _scale.y, _scale.z);
                        _scaleGroundTrigger = new Vector3(x, _scaleGroundTrigger.y, _scaleGroundTrigger.z);
                    }
                    else if (content.StartsWith(@"/scaley")) {
                        content = content.Replace(@"/scaley", "").Trim();

                        if (!float.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out float y))
                            return;

                        _scale = new Vector3(_scale.x, y, _scale.z);
                        _scaleGroundTrigger = new Vector3(_scaleGroundTrigger.x, y, _scaleGroundTrigger.z);
                    }
                    else if (content.StartsWith(@"/scalez")) {
                        content = content.Replace(@"/scalez", "").Trim();

                        if (!float.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out float z))
                            return;

                        _scale = new Vector3(_scale.x, _scale.y, z);
                        _scaleGroundTrigger = new Vector3(_scaleGroundTrigger.x, _scaleGroundTrigger.y, z);
                    }
                    else if (content.StartsWith(@"/offsetx")) {
                        content = content.Replace(@"/offsetx", "").Trim();

                        if (!float.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out float x))
                            return;

                        _offset = new Vector3(x, _offset.y, _offset.z);
                        _offsetGroundTrigger = new Vector3(x, _offsetGroundTrigger.y, _offsetGroundTrigger.z);
                    }
                    else if (content.StartsWith(@"/offsety")) {
                        content = content.Replace(@"/offsety", "").Trim();

                        if (!float.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out float y))
                            return;

                        _offset = new Vector3(_offset.x, y, _offset.z);
                        _offsetGroundTrigger = new Vector3(_offsetGroundTrigger.x, y, _offsetGroundTrigger.z);
                    }
                    else if (content.StartsWith(@"/offsetz")) {
                        content = content.Replace(@"/offsetz", "").Trim();

                        if (!float.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out float z))
                            return;

                        _offset = new Vector3(_offset.x, _offset.y, z);
                        _offsetGroundTrigger = new Vector3(_offsetGroundTrigger.x, _offsetGroundTrigger.y, z);
                    }

                    RevertBetterGoalTriggers();
                    BetterGoalTriggersFunc();
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(ChatManager_Client_SendChatMessage_Patch)} Postfix().\n{ex}", ServerConfig);
                }
            }
        }*/

        /// <summary>
        /// Function that launches when the mod is being enabled.
        /// </summary>
        /// <returns>Bool, true if the mod successfully enabled.</returns>
        public bool OnEnable() {
            try {
                Logging.Log($"Enabling...", ServerConfig, true);

                if (Application.version != Constants.CURRENT_APPLICATION_VERSION)
                    Logging.LogWarning($"Server game version is {Application.version} and not {Constants.CURRENT_APPLICATION_VERSION} !", ServerConfig);

                _harmony.PatchAll();

                Logging.Log("Setting server sided config.", ServerConfig, true);
                ServerConfig = Configs.ServerConfig.ReadConfig();

                Logging.Log("Subscribing to events.", ServerConfig, true);

                _eventListener.Subscribe<ClientConnectedToServer>(Event_Server_OnClientConnectedToServer);
                _eventListener.Subscribe<ClientConnected>(Event_Client_OnClientConnected);
                _eventListener.Subscribe<LevelSpawned>(Event_Everyone_OnLevelSpawned);
                _eventListener.Subscribe<PuckSpawned>(Event_Everyone_OnPuckSpawned);
                ModEvents.AddEventListener(nameof(Event_CompetitiveAdjustments_OnArenaSync), Event_CompetitiveAdjustments_OnArenaSync);

                // If the mod is enabled while a level is already loaded, its goals can be bettered right away.
                try {
                    BetterGoalTriggersFunc();
                }
                catch (Exception ex) {
                    Logging.LogError($"Error while applying better goal triggers on enable.\n{ex}", ServerConfig);
                }

                Logging.Log($"Enabled.", ServerConfig, true);

                return true;
            }
            catch (Exception ex) {
                Logging.LogError($"Failed to enable.\n{ex}", ServerConfig);
                return false;
            }
        }

        /// <summary>
        /// Function that launches when the mod is being disabled.
        /// </summary>
        /// <returns>Bool, true if the mod successfully disabled.</returns>
        public bool OnDisable() {
            try {
                Logging.Log($"Disabling...", ServerConfig, true);

                Logging.Log("Unsubscribing from events.", ServerConfig, true);

                _eventListener.Dispose();
                ModEvents.RemoveEventListener(nameof(Event_CompetitiveAdjustments_OnArenaSync), Event_CompetitiveAdjustments_OnArenaSync);

                RevertBetterGoalTriggers();

                _harmony.UnpatchSelf();

                Logging.Log($"Disabled.", ServerConfig, true);
                return true;
            }
            catch (Exception ex) {
                Logging.LogError($"Failed to disable.\n{ex}", ServerConfig);
                return false;
            }
        }
    }
}
