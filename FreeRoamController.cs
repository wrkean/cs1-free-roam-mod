using System;
using System.Collections.Generic;
using ColossalFramework;
using ColossalFramework.UI;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Core gameplay controller: player-controlled walking and driving with a third-person
    /// camera, HUD and safe save/restore of the game camera, UI and cursor state.
    /// </summary>
    public class FreeRoamController : MonoBehaviour
    {
        public static FreeRoamController Instance;

        public static bool IsActive
        {
            get { return Instance != null && (Instance.active || Instance.selectingStart); }
        }

        private bool active;
        private bool selectingStart;
        private bool driving;

        // Saved game state.
        private Camera gameCamera;
        private CameraController cameraController;
        private Vector3 savedCamPos;
        private Quaternion savedCamRot;
        private Rect savedCamRect;
        private float savedFov;
        private float savedNear;
        private bool savedCameraControllerEnabled;
        private Camera uiCamera;
        private bool savedUiCameraEnabled;
        private CursorLockMode savedCursorLock;
        private bool savedCursorVisible;

        // Walking state.
        private CharacterRig character;
        private Vector3 playerPos;
        private Vector3 playerPlanarVel;
        private float playerVerticalVel;
        private bool playerGrounded;
        private float playerYaw;
        private const float WalkSpeed = 4.6f;
        private const float SprintSpeed = 9.5f;
        private const float PlayerRadius = 0.75f;
        private const float PlayerGravity = 28f;
        private const float PlayerJumpSpeed = 11.5f;

        // Driving state.
        private VehicleRig vehicle;
        private bool hasVehicle;
        private WorldVehicles.Pick promptPick;
        private bool vehiclePromptOpen;
        private Vector3 vehiclePos;
        private Quaternion vehicleRotation = Quaternion.identity;
        private float vehicleYaw;
        private float vehicleSpeed;
        private float vehicleSteer; // degrees
        private float wheelDistance;
        private const float NearbyVehicleRadius = 40f;
        private VehicleAudio vehicleAudio;
        private RadialMap radialMap = new RadialMap();
        private bool selectingWaypoint;
        private bool hasWaypoint;
        private Vector3 waypoint;
        private List<Vector3> route;
        private float routeDistance;
        private Vector3 routeOrigin;
        private float nextRouteUpdate;
        private GameObject waypointObject;
        private const float MaxForwardSpeed = 55f;   // ~92 km/h in game units
        private const float MaxReverseSpeed = 18f;
        private const float CarAccel = 14f;
        private const float CarReverseAccel = 9f;
        private const float CarBrakeDecel = 30f;
        private const float CarHandbrakeDecel = 38f;

        // Camera orbit state.
        private bool firstPerson;
        private float cameraYaw;
        private float cameraPitch = 14f;
        private float driveCamYaw;
        private float driveCamYawVelocity;
        private float lastVehicleYaw;
        private float driveCamPitch = 18f;
        private float zoom = 1f;
        private float lastManualLook = -10f;
        private float ignoreLookUntil;

        // Start-location hover indicator.
        private bool startHoverValid;
        private Vector3 startHoverPos;
        private float nextHoverCheck;

        // HUD.
        private bool hudVisible = true;
        private string message = string.Empty;
        private float messageUntil;
        private GUIStyle panelStyle;
        private GUIStyle titleStyle;
        private GUIStyle textStyle;
        private GUIStyle modeStyle;
        private GUIStyle speedStyle;
        private Texture2D panelTexture;
        private Texture2D whiteTexture;
        private Texture2D markerTexture;
        private GUIStyle smallButtonStyle;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (active) Exit();
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (selectingWaypoint)
            {
                UpdateWaypointSelection();
                return;
            }
            if (!active)
            {
                if (selectingStart)
                {
                    UpdateStartSelection();
                    return;
                }
                if (Input.GetKeyDown(KeyCode.F5))
                {
                    if (CanEnter()) BeginStartSelection();
                }
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0.0001f) dt = 0.016f;

            if (vehiclePromptOpen)
            {
                UpdateVehiclePromptInput();
                return;
            }

            if (Input.GetKeyDown(KeyCode.F5) || Input.GetKeyDown(KeyCode.Escape))
            {
                Exit();
                return;
            }

            if (gameCamera == null)
            {
                gameCamera = Camera.main;
                if (gameCamera == null)
                {
                    Exit();
                    return;
                }
            }

            HandleMouseLook();
            HandleZoom();

            if (driving)
            {
                UpdateDriving(dt);
            }
            else
            {
                UpdateWalking(dt);
            }

            HandleModeKeys();

            radialMap.Update(driving ? vehiclePos : playerPos, driving ? vehicleYaw : cameraYaw);

            if (hasWaypoint && Time.unscaledTime >= nextRouteUpdate &&
                (route == null || (playerPos - routeOrigin).sqrMagnitude > 2500f))
            {
                nextRouteUpdate = Time.unscaledTime + 2f;
                RecomputeRoute(false);
            }
        }

        private bool CanEnter()
        {
            if (ToolsModifierControl.isGame != true) return false;
            if (Singleton<LoadingManager>.exists && !Singleton<LoadingManager>.instance.m_loadingComplete) return false;
            if (UIView.HasModalInput() || UIView.HasInputFocus()) return false;
            if (Camera.main == null) return false;
            if (ToolsModifierControl.cameraController == null) return false;
            return true;
        }

        private void BeginStartSelection()
        {
            try
            {
                ToolsModifierControl.SetTool<DefaultTool>();
                selectingStart = true;
                startHoverValid = false;
                nextHoverCheck = 0f;
                message = string.Empty;
                messageUntil = 0f;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Debug.Log("[FreeRoam] Start location selection opened.");
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Failed to open start selection: " + e);
                selectingStart = false;
            }
        }

        private void CancelStartSelection()
        {
            if (!selectingStart) return;
            selectingStart = false;
            startHoverValid = false;
            message = string.Empty;
            messageUntil = 0f;
            Debug.Log("[FreeRoam] Start location selection cancelled.");
        }

        private void UpdateStartSelection()
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.F5))
            {
                CancelStartSelection();
                return;
            }
            UpdateStartHover();
            if (!Input.GetMouseButtonDown(0)) return;
            if (UIView.HasModalInput() || UIView.HasInputFocus()) return;

            Vector3 mouse = Input.mousePosition;
            // Ignore clicks over the game's bottom toolbar.
            if (mouse.y < Mathf.Max(110f, Screen.height * 0.1f)) return;
            if (!startHoverValid)
            {
                ShowMessage("Pick a dry spot on land.");
                return;
            }
            bool onRoad;
            Vector3 start = Ground.FindSpawn(startHoverPos.x, startHoverPos.z, false, out onRoad);
            selectingStart = false;
            startHoverValid = false;
            Enter(start);
        }

        /// <summary>Ray-marches the point under the cursor so the start marker can be drawn.</summary>
        private void UpdateStartHover()
        {
            if (Time.unscaledTime < nextHoverCheck) return;
            nextHoverCheck = Time.unscaledTime + 0.05f;
            startHoverValid = false;

            Vector3 mouse = Input.mousePosition;
            if (mouse.y < Mathf.Max(110f, Screen.height * 0.1f)) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(mouse);
            Vector3 hit;
            if (!Ground.TryRaycastGround(ray, out hit)) return;
            Ground.Sample sample = Ground.SampleAt(hit.x, hit.z, hit.y + 1f, 3.5f, 4f);
            if (sample.IsDeepWater) return;
            startHoverPos = new Vector3(hit.x, sample.height, hit.z);
            startHoverValid = true;
        }

        /// <summary>Runs the simulation at normal speed. Safe to call repeatedly.</summary>
        private void SetNormalSimulationSpeed()
        {
            SimulationManager sim = Singleton<SimulationManager>.instance;
            if (sim == null) return;
            if (sim.SelectedSimulationSpeed == 1 && !sim.SimulationPaused) return;
            sim.SelectedSimulationSpeed = 1;
            Debug.Log("[FreeRoam] Simulation speed set to normal.");
        }

        private void Enter(Vector3 start)
        {
            try
            {
                SetNormalSimulationSpeed();
                gameCamera = Camera.main;
                cameraController = ToolsModifierControl.cameraController;
                if (gameCamera == null || cameraController == null) return;

                savedCamPos = gameCamera.transform.position;
                savedCamRot = gameCamera.transform.rotation;
                savedCamRect = gameCamera.rect;
                savedFov = gameCamera.fieldOfView;
                savedNear = gameCamera.nearClipPlane;
                savedCameraControllerEnabled = cameraController.enabled;

                UIView view = UIView.GetAView();
                uiCamera = view != null ? view.uiCamera : null;
                savedUiCameraEnabled = uiCamera != null && uiCamera.enabled;

                savedCursorLock = Cursor.lockState;
                savedCursorVisible = Cursor.visible;

                cameraController.enabled = false;
                ToolsModifierControl.SetTool<DefaultTool>();
                gameCamera.rect = new Rect(0f, 0f, 1f, 1f);
                gameCamera.fieldOfView = 68f;
                gameCamera.nearClipPlane = 0.15f;
                if (uiCamera != null) uiCamera.enabled = false;
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;

                // Start at the location the player picked on the map.
                playerPos = start;
                playerPlanarVel = Vector3.zero;
                playerVerticalVel = 0f;
                playerGrounded = true;

                Vector3 camFwd = savedCamRot * Vector3.forward;
                camFwd.y = 0f;
                if (camFwd.sqrMagnitude < 0.001f) camFwd = Vector3.forward;
                camFwd.Normalize();
                playerYaw = Mathf.Atan2(camFwd.x, camFwd.z) * Mathf.Rad2Deg;
                cameraYaw = playerYaw;
                cameraPitch = 16f;
                zoom = 1f;

                if (character == null) character = new CharacterRig(this);
                character.Create();
                character.UpdateCharacter(playerPos, Quaternion.Euler(0f, playerYaw, 0f), Vector3.zero, true, 0.016f);

                driving = false;
                hasVehicle = false;
                firstPerson = false;
                vehiclePromptOpen = false;
                active = true;
                RefreshCharacterVisibility();

                ShowMessage("Free Roam active — WASD to walk, Tab to drive, F5/Esc to exit.");
                Debug.Log("[FreeRoam] Entered free roam at " + playerPos + " (character: " + character.SourceName + ")");
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Failed to enter free roam: " + e);
                active = true;
                Exit();
            }
        }

        public void ExitNow()
        {
            if (selectingWaypoint) ResumeFromWaypoint();
            else if (vehiclePromptOpen) CloseVehiclePrompt();
            else if (active) Exit();
            else if (selectingStart) CancelStartSelection();
        }

        private void Exit()
        {
            if (!active)
            {
                return;
            }
            // Remember where the player actually is when leaving, so the camera can stay there.
            Vector3 exitFocus = driving ? vehiclePos : playerPos;
            if (vehicleAudio != null) vehicleAudio.Stop();
            ClearWaypoint(false);
            active = false;
            driving = false;
            vehiclePromptOpen = false;
            firstPerson = false;

            try
            {
                if (character != null)
                {
                    character.Cleanup();
                    character = null;
                }
                if (vehicle != null)
                {
                    vehicle.Cleanup();
                    vehicle = null;
                }
                hasVehicle = false;

                bool returnToExit = Mod.ReturnToExitPosition;
                if (gameCamera != null)
                {
                    gameCamera.rect = savedCamRect;
                    gameCamera.fieldOfView = savedFov;
                    gameCamera.nearClipPlane = savedNear;
                    if (!returnToExit)
                    {
                        gameCamera.transform.position = savedCamPos;
                        gameCamera.transform.rotation = savedCamRot;
                    }
                }
                if (cameraController != null)
                {
                    if (returnToExit)
                    {
                        // Keep the current view angle/zoom but focus the camera on the exit spot.
                        MoveGameCameraTo(exitFocus);
                    }
                    cameraController.enabled = savedCameraControllerEnabled;
                }
                if (uiCamera != null)
                {
                    uiCamera.enabled = savedUiCameraEnabled;
                }
                Cursor.lockState = savedCursorLock;
                Cursor.visible = savedCursorVisible;
                Debug.Log("[FreeRoam] Exited free roam; game camera/UI restored.");
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Error while exiting free roam: " + e);
            }
        }

        private void ShowMessage(string text)
        {
            message = text;
            messageUntil = Time.unscaledTime + 3.0f;
        }

        private void RefreshCharacterVisibility()
        {
            if (character != null)
            {
                character.SetVisible(active && !driving && !firstPerson);
            }
            RefreshVehicleVisibility();
        }

        private void RefreshVehicleVisibility()
        {
            if (vehicle != null)
            {
                // The car model blocks the view from the driver's seat, so hide it in first person.
                vehicle.SetVisible(!(driving && firstPerson));
            }
        }

        private void ToggleCameraView()
        {
            firstPerson = !firstPerson;
            lastManualLook = -10f;
            if (driving)
            {
                driveCamYaw = vehicleYaw;
                driveCamPitch = firstPerson ? 0f : 18f;
            }
            else if (firstPerson)
            {
                playerYaw = cameraYaw;
                cameraPitch = 0f;
            }
            else
            {
                cameraPitch = 14f;
                cameraYaw = playerYaw;
            }
            RefreshCharacterVisibility();
            RefreshVehicleVisibility();
            ShowMessage(firstPerson ? "First-person view." : "Third-person view.");
        }

        private void HandleMouseLook()
        {
            if (Time.unscaledTime < ignoreLookUntil) return;
            float mx = Input.GetAxis("Mouse X");
            float my = Input.GetAxis("Mouse Y");
            if (Mathf.Abs(mx) > 0.0001f || Mathf.Abs(my) > 0.0001f)
            {
                lastManualLook = Time.unscaledTime;
            }
            if (driving)
            {
                driveCamYaw += mx * 2.4f;
                if (driveCamYaw > 180f) driveCamYaw -= 360f;
                if (driveCamYaw < -180f) driveCamYaw += 360f;
                float minP = firstPerson ? -70f : -6f;
                float maxP = firstPerson ? 70f : 65f;
                driveCamPitch = Mathf.Clamp(driveCamPitch - my * 2.0f, minP, maxP);
            }
            else
            {
                cameraYaw += mx * 2.4f;
                if (cameraYaw > 180f) cameraYaw -= 360f;
                if (cameraYaw < -180f) cameraYaw += 360f;
                float minP = firstPerson ? -85f : -25f;
                float maxP = firstPerson ? 85f : 72f;
                cameraPitch = Mathf.Clamp(cameraPitch - my * 2.0f, minP, maxP);
            }
        }

        private void HandleZoom()
        {
            if (firstPerson) return;
            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (Mathf.Abs(scroll) > 0.0001f)
            {
                zoom = Mathf.Clamp(zoom - scroll * 0.45f, 0.55f, 1.6f);
            }
        }

        /// <summary>Hands the camera back to the game so the user can click a waypoint on the map.</summary>
        private void BeginWaypointSelection()
        {
            if (selectingWaypoint) return;
            selectingWaypoint = true;
            message = string.Empty;
            messageUntil = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (gameCamera != null)
            {
                gameCamera.rect = savedCamRect;
                gameCamera.fieldOfView = savedFov;
                gameCamera.nearClipPlane = savedNear;
            }
            if (uiCamera != null) uiCamera.enabled = savedUiCameraEnabled;
            if (cameraController != null)
            {
                MoveGameCameraTo(driving ? vehiclePos : playerPos);
                cameraController.enabled = savedCameraControllerEnabled;
            }
            ToolsModifierControl.SetTool<DefaultTool>();
            Debug.Log("[FreeRoam] Waypoint selection opened.");
        }

        private void ResumeFromWaypoint()
        {
            if (!selectingWaypoint) return;
            selectingWaypoint = false;
            if (cameraController != null) cameraController.enabled = false;
            ToolsModifierControl.SetTool<DefaultTool>();
            if (gameCamera != null)
            {
                gameCamera.rect = new Rect(0f, 0f, 1f, 1f);
                gameCamera.fieldOfView = 68f;
                gameCamera.nearClipPlane = 0.15f;
            }
            if (uiCamera != null) uiCamera.enabled = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            // Ignore the first mouse delta after re-locking the cursor.
            ignoreLookUntil = Time.unscaledTime + 0.1f;
        }

        private void MoveGameCameraTo(Vector3 point)
        {
            if (cameraController == null) return;
            float focusY = Ground.SampleAt(point.x, point.z, point.y + 1f, 3.5f, 6f).height;
            Vector3 focus = new Vector3(point.x, focusY, point.z);
            Vector3 oldTarget = cameraController.m_targetPosition;
            Vector3 delta = focus - oldTarget;
            delta.y = 0f;
            cameraController.m_targetPosition = oldTarget + delta;
            cameraController.m_currentPosition += delta;
            cameraController.m_targetHeight = focusY;
            cameraController.m_currentHeight = focusY;
        }

        private void UpdateWaypointSelection()
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.G))
            {
                ResumeFromWaypoint();
                return;
            }
            if (!Input.GetMouseButtonDown(0)) return;
            if (UIView.HasModalInput() || UIView.HasInputFocus()) return;

            Vector3 mouse = Input.mousePosition;
            if (mouse.y < Mathf.Max(110f, Screen.height * 0.1f)) return;

            Camera cam = Camera.main;
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(mouse);
            Vector3 hit;
            if (!Ground.TryRaycastGround(ray, out hit))
            {
                ShowMessage("Pick a dry spot on land.");
                return;
            }
            waypoint = hit;
            hasWaypoint = true;
            radialMap.HasWaypoint = true;
            radialMap.Waypoint = waypoint;
            ShowWaypointMarker();
            RecomputeRoute(true);
            Debug.Log("[FreeRoam] Waypoint set at " + waypoint);
            ResumeFromWaypoint();
        }

        private void ClearWaypoint(bool announce)
        {
            if (!hasWaypoint) return;
            hasWaypoint = false;
            route = null;
            routeDistance = 0f;
            radialMap.HasWaypoint = false;
            radialMap.Route = null;
            HideWaypointMarker();
            if (announce) ShowMessage("Waypoint cleared.");
        }

        private void RecomputeRoute(bool announce)
        {
            if (!hasWaypoint) return;
            Vector3 from = driving ? vehiclePos : playerPos;
            List<Vector3> points;
            float distance;
            if (RouteFinder.FindRoute(from, waypoint, out points, out distance))
            {
                route = points;
                routeDistance = distance;
                routeOrigin = from;
                radialMap.Route = route;
                if (announce) ShowMessage("Route found: " + Mathf.RoundToInt(distance) + " m.");
            }
            else
            {
                route = null;
                radialMap.Route = null;
                if (announce) ShowMessage("No road route found to that spot.");
            }
        }

        private void ShowWaypointMarker()
        {
            if (waypointObject == null)
            {
                waypointObject = new GameObject("FreeRoamWaypoint");
                waypointObject.transform.SetParent(transform, false);
                Material mat = VisualUtil.CreateMaterial(new Color(1f, 0.35f, 0.8f, 1f), null);
                VisualUtil.CreatePrimitivePart(waypointObject.transform, PrimitiveType.Cube, "Beam",
                    new Vector3(0f, 18f, 0f), new Vector3(0.6f, 36f, 0.6f), Quaternion.identity, mat);
                VisualUtil.CreatePrimitivePart(waypointObject.transform, PrimitiveType.Cylinder, "Base",
                    new Vector3(0f, 0.15f, 0f), new Vector3(6f, 0.15f, 6f), Quaternion.identity, mat);
            }
            waypointObject.transform.position = waypoint;
            waypointObject.SetActive(true);
        }

        private void HideWaypointMarker()
        {
            if (waypointObject != null) waypointObject.SetActive(false);
        }

        private void HandleModeKeys()
        {
            if (Input.GetKeyDown(KeyCode.G))
            {
                BeginWaypointSelection();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Backspace))
            {
                ClearWaypoint(true);
                return;
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                hudVisible = !hudVisible;
                return;
            }
            if (Input.GetKeyDown(KeyCode.M))
            {
                radialMap.Visible = !radialMap.Visible;
                return;
            }
            if (Input.GetKeyDown(KeyCode.V))
            {
                ToggleCameraView();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                if (driving)
                {
                    LeaveVehicle();
                }
                else
                {
                    if (!TryEnterOwnVehicle())
                    {
                        SpawnAndEnterVehicle();
                    }
                }
            }
            else if (!driving && Input.GetKeyDown(KeyCode.E))
            {
                if (!TryEnterOwnVehicle() && !TryEnterNearbyVehicle())
                {
                    ShowMessage("No vehicle nearby — press Tab to summon the pickup.");
                }
            }

            if (!driving && Input.GetMouseButtonDown(0))
            {
                TrySelectVehicleUnderCrosshair();
            }

            if (Input.GetKeyDown(KeyCode.R))
            {
                if (driving)
                {
                    bool onRoad;
                    Vector3 sp = Ground.FindSpawn(vehiclePos.x, vehiclePos.z, false, out onRoad);
                    vehiclePos = sp;
                    vehicleSpeed = 0f;
                    vehicleSteer = 0f;
                    vehicleRotation = Quaternion.Euler(0f, vehicleYaw, 0f);
                    if (vehicle != null)
                    {
                        vehicle.SetTransform(vehiclePos, vehicleRotation);
                        vehicle.UpdateVisuals(0f, wheelDistance, 0f, true, true);
                    }
                    ShowMessage("Car reset.");
                }
                else
                {
                    bool onRoad;
                    playerPos = Ground.FindSpawn(playerPos.x, playerPos.z, false, out onRoad);
                    playerPlanarVel = Vector3.zero;
                    playerVerticalVel = 0f;
                    playerGrounded = true;
                    ShowMessage("Position reset.");
                }
            }
        }

        private void TrySelectVehicleUnderCrosshair()
        {
            if (gameCamera == null || vehiclePromptOpen) return;
            if (UIView.HasModalInput() || UIView.HasInputFocus()) return;
            Vector3 screenCenter = new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f);
            Ray ray = gameCamera.ScreenPointToRay(screenCenter);
            WorldVehicles.Pick pick;
            if (!WorldVehicles.TryPickAtRay(ray, 150f, out pick)) return;
            promptPick = pick;
            vehiclePromptOpen = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            message = string.Empty;
            messageUntil = 0f;
            Debug.Log("[FreeRoam] Selected world vehicle: " + pick.name + " parked=" + pick.parked + " id=" + pick.id);
        }

        private void UpdateVehiclePromptInput()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CloseVehiclePrompt();
                return;
            }
            if (Input.GetKeyDown(KeyCode.F5))
            {
                vehiclePromptOpen = false;
                Exit();
                return;
            }
            if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                AcceptVehiclePrompt();
            }
        }

        private void CloseVehiclePrompt()
        {
            if (!vehiclePromptOpen) return;
            vehiclePromptOpen = false;
            if (active)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void AcceptVehiclePrompt()
        {
            WorldVehicles.Pick pick = promptPick;
            vehiclePromptOpen = false;
            if (active)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            if (!CaptureAndEnterVehicle(pick))
            {
                ShowMessage("That vehicle is no longer available.");
            }
        }

        // ------------------------------------------------------------------ Walking

        private void UpdateWalking(float dt)
        {
            float h = 0f;
            float v = 0f;
            if (Input.GetKey(KeyCode.D)) h += 1f;
            if (Input.GetKey(KeyCode.A)) h -= 1f;
            if (Input.GetKey(KeyCode.W)) v += 1f;
            if (Input.GetKey(KeyCode.S)) v -= 1f;
            bool sprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            Quaternion camYawRot = Quaternion.Euler(0f, cameraYaw, 0f);
            Vector3 fwd = camYawRot * Vector3.forward;
            Vector3 right = camYawRot * Vector3.right;
            Vector3 moveDir = fwd * v + right * h;
            if (moveDir.sqrMagnitude > 1f) moveDir.Normalize();

            float maxSpeed = sprint ? SprintSpeed : WalkSpeed;
            Vector3 desired = moveDir * maxSpeed;
            float accel = playerGrounded ? 42f : 16f;
            playerPlanarVel = Vector3.MoveTowards(playerPlanarVel, desired, accel * dt);

            if (firstPerson)
            {
                playerYaw = cameraYaw;
            }
            else if (moveDir.sqrMagnitude > 0.001f)
            {
                float targetYaw = Mathf.Atan2(moveDir.x, moveDir.z) * Mathf.Rad2Deg;
                playerYaw = Mathf.MoveTowardsAngle(playerYaw, targetYaw, 720f * dt);
            }

            if (playerGrounded && Input.GetKeyDown(KeyCode.Space))
            {
                playerVerticalVel = PlayerJumpSpeed;
                playerGrounded = false;
            }

            Vector3 planarMove = playerPlanarVel * dt;
            Vector3 cand = playerPos + planarMove;

            bool blocked = false;
            if (planarMove.sqrMagnitude > 0.0000001f)
            {
                Vector3 dir = planarMove.normalized;
                float dist = planarMove.magnitude + PlayerRadius;
                if (Ground.BuildingBlocked(playerPos, dir, dist, 0.5f) ||
                    Ground.BuildingBlocked(playerPos, dir, dist, 1.4f))
                {
                    blocked = true;
                }
            }

            if (cand.x < -8450f || cand.x > 8450f || cand.z < -8450f || cand.z > 8450f)
            {
                blocked = true;
            }

            Ground.Sample sample = Ground.SampleAt(cand.x, cand.z, playerPos.y + 1.5f, 2.4f, 5f);
            if (sample.IsDeepWater)
            {
                blocked = true;
            }
            if (!blocked)
            {
                float stepUp = sample.height - playerPos.y;
                if (stepUp > 1.25f)
                {
                    blocked = true;
                }
            }

            if (blocked)
            {
                playerPlanarVel = Vector3.zero;
                sample = Ground.SampleAt(playerPos.x, playerPos.z, playerPos.y + 1.5f, 2.4f, 5f);
            }
            else
            {
                playerPos.x = cand.x;
                playerPos.z = cand.z;
            }

            float groundY = sample.height;
            if (playerGrounded)
            {
                float diff = groundY - playerPos.y;
                if (diff < -1.4f)
                {
                    // Walked off a ledge.
                    playerGrounded = false;
                    playerVerticalVel = 0f;
                    playerPos.y += playerVerticalVel * dt;
                }
                else
                {
                    playerPos.y = Mathf.Lerp(playerPos.y, groundY, 1f - Mathf.Exp(-22f * dt));
                }
            }
            else
            {
                playerVerticalVel -= PlayerGravity * dt;
                playerPos.y += playerVerticalVel * dt;
                if (playerPos.y <= groundY && playerVerticalVel <= 0f)
                {
                    playerPos.y = groundY;
                    playerVerticalVel = 0f;
                    playerGrounded = true;
                }
            }

            if (character != null)
            {
                character.UpdateCharacter(playerPos, Quaternion.Euler(0f, playerYaw, 0f), playerPlanarVel, playerGrounded, dt);
            }
        }

        // ------------------------------------------------------------------ Driving

        /// <summary>
        /// Samples the surface around the car without picking up overpasses or footbridges above it.
        /// The downward ray starts only ~2 m above the car base instead of 5 m.
        /// </summary>
        private Ground.Sample SampleDrivingSurface(float x, float z)
        {
            return Ground.SampleAt(x, z, vehiclePos.y + 1.5f, 0.5f, 6f);
        }

        private void UpdateDriving(float dt)
        {
            float throttle = 0f;
            float steerIn = 0f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) throttle += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) throttle -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) steerIn += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) steerIn -= 1f;
            bool handbrake = Input.GetKey(KeyCode.Space);

            bool braking = false;
            if (throttle > 0f)
            {
                if (vehicleSpeed < -0.8f)
                {
                    vehicleSpeed = Mathf.MoveTowards(vehicleSpeed, 0f, CarBrakeDecel * dt);
                    braking = true;
                }
                else
                {
                    float headroom = 1f - Mathf.Clamp01(vehicleSpeed / MaxForwardSpeed);
                    vehicleSpeed += CarAccel * headroom * dt;
                }
            }
            else if (throttle < 0f)
            {
                if (vehicleSpeed > 0.8f)
                {
                    vehicleSpeed = Mathf.MoveTowards(vehicleSpeed, 0f, CarBrakeDecel * dt);
                    braking = true;
                }
                else
                {
                    vehicleSpeed -= CarReverseAccel * dt;
                }
            }
            else
            {
                float drag = 1.6f + 0.022f * vehicleSpeed * vehicleSpeed;
                vehicleSpeed = Mathf.MoveTowards(vehicleSpeed, 0f, drag * dt);
            }

            if (handbrake)
            {
                vehicleSpeed = Mathf.MoveTowards(vehicleSpeed, 0f, CarHandbrakeDecel * dt);
                braking = true;
            }

            vehicleSpeed = Mathf.Clamp(vehicleSpeed, -MaxReverseSpeed, MaxForwardSpeed);

            float speedAbs = Mathf.Abs(vehicleSpeed);
            float maxSteer = Mathf.Lerp(32f, 5.5f, Mathf.Clamp01(speedAbs / MaxForwardSpeed));
            float targetSteer = steerIn * maxSteer;
            float steerRate = Mathf.Abs(steerIn) > 0.01f ? 130f : 220f;
            vehicleSteer = Mathf.MoveTowards(vehicleSteer, targetSteer, steerRate * dt);

            float wheelBase = Mathf.Max(5f, (vehicle != null ? vehicle.Length : 8.8f) * 0.6f);
            if (speedAbs > 0.01f)
            {
                float yawRate = (vehicleSpeed / wheelBase) * Mathf.Tan(vehicleSteer * Mathf.Deg2Rad) * Mathf.Rad2Deg;
                vehicleYaw += yawRate * dt;
                if (vehicleYaw > 180f) vehicleYaw -= 360f;
                if (vehicleYaw < -180f) vehicleYaw += 360f;
            }

            if (vehicleAudio != null)
            {
                vehicleAudio.Tick(vehicleSpeed, MaxForwardSpeed, throttle, handbrake, dt);
            }

            wheelDistance += vehicleSpeed * dt;
            Quaternion yawRot = Quaternion.Euler(0f, vehicleYaw, 0f);
            Vector3 fwd = yawRot * Vector3.forward;
            Vector3 move = fwd * (vehicleSpeed * dt);
            float moveDist = move.magnitude;

            bool blocked = false;
            if (moveDist > 0.00001f)
            {
                Vector3 dir = move / moveDist;
                float radius = (vehicle != null ? vehicle.Width : 3.8f) * 0.38f;
                float probe = moveDist + radius;
                if (Ground.BuildingBlocked(vehiclePos, dir, probe, 0.6f) ||
                    Ground.BuildingBlocked(vehiclePos, dir, probe, 1.9f))
                {
                    blocked = true;
                }
            }

            Vector3 cand = vehiclePos + move;
            if (cand.x < -8450f || cand.x > 8450f || cand.z < -8450f || cand.z > 8450f)
            {
                blocked = true;
            }

            Ground.Sample sample = SampleDrivingSurface(cand.x, cand.z);
            if (sample.IsDeepWater)
            {
                blocked = true;
            }
            // Roads and ramps are drivable surfaces, never walls. Only steep terrain blocks the car.
            if (!blocked && moveDist > 0.00001f && !sample.onNetwork)
            {
                float maxClimb = Mathf.Max(0.5f, moveDist * 0.75f + 0.06f);
                if (sample.height - vehiclePos.y > maxClimb)
                {
                    blocked = true;
                }
            }

            if (blocked)
            {
                // Bounce back slightly and stop.
                vehicleSpeed = -vehicleSpeed * 0.12f;
                sample = SampleDrivingSurface(vehiclePos.x, vehiclePos.z);
            }
            else
            {
                vehiclePos.x = cand.x;
                vehiclePos.z = cand.z;
            }

            if (!blocked)
            {
                // Follow the surface, letting steep ramps move the car vertically faster at speed.
                float maxVerticalRate = Mathf.Max(3f, speedAbs * 0.9f);
                vehiclePos.y = Mathf.MoveTowards(vehiclePos.y, sample.height, maxVerticalRate * dt + 0.02f);
            }

            // Align the car with the surface using four ground samples.
            float halfL = Mathf.Max(2.0f, (vehicle != null ? vehicle.Length : 8.8f) * 0.36f);
            float halfW = Mathf.Max(1.0f, (vehicle != null ? vehicle.Width : 3.8f) * 0.4f);
            Vector3 rightVec = yawRot * Vector3.right;
            float frontH = SampleDrivingSurface(vehiclePos.x + fwd.x * halfL, vehiclePos.z + fwd.z * halfL).height;
            float backH = SampleDrivingSurface(vehiclePos.x - fwd.x * halfL, vehiclePos.z - fwd.z * halfL).height;
            float rightH = SampleDrivingSurface(vehiclePos.x + rightVec.x * halfW, vehiclePos.z + rightVec.z * halfW).height;
            float leftH = SampleDrivingSurface(vehiclePos.x - rightVec.x * halfW, vehiclePos.z - rightVec.z * halfW).height;
            frontH = Mathf.Clamp(frontH, vehiclePos.y - 2.0f, vehiclePos.y + 2.0f);
            backH = Mathf.Clamp(backH, vehiclePos.y - 2.0f, vehiclePos.y + 2.0f);
            rightH = Mathf.Clamp(rightH, vehiclePos.y - 1.5f, vehiclePos.y + 1.5f);
            leftH = Mathf.Clamp(leftH, vehiclePos.y - 1.5f, vehiclePos.y + 1.5f);
            float pitch = -Mathf.Atan2(frontH - backH, halfL * 2f) * Mathf.Rad2Deg;
            float roll = Mathf.Atan2(rightH - leftH, halfW * 2f) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, -30f, 30f);
            roll = Mathf.Clamp(roll, -22f, 22f);
            Quaternion targetRot = yawRot * Quaternion.Euler(pitch, 0f, roll);
            vehicleRotation = Quaternion.Slerp(vehicleRotation, targetRot, 1f - Mathf.Exp(-12f * dt));

            if (vehicle != null)
            {
                vehicle.SetTransform(vehiclePos, vehicleRotation);
                vehicle.UpdateVisuals(vehicleSteer * Mathf.Deg2Rad, wheelDistance, vehicleSpeed, braking || handbrake, true);
            }

            if (firstPerson)
            {
                // Keep the driver's view locked to the car while steering, preserving mouse-look offset.
                driveCamYaw += Mathf.DeltaAngle(lastVehicleYaw, vehicleYaw);
                driveCamYawVelocity = 0f;
            }
            else if (Time.unscaledTime - lastManualLook > 0.7f && speedAbs > 1f)
            {
                // Gently ease the chase camera back behind the car when the player isn't looking around.
                float blend = Mathf.Clamp01(speedAbs / 18f);
                float smoothTime = Mathf.Lerp(1.1f, 0.55f, blend);
                driveCamYaw = Mathf.SmoothDampAngle(driveCamYaw, vehicleYaw, ref driveCamYawVelocity, smoothTime, Mathf.Infinity, dt);
            }
            else
            {
                driveCamYawVelocity = 0f;
            }
            if (driveCamYaw > 180f) driveCamYaw -= 360f;
            if (driveCamYaw < -180f) driveCamYaw += 360f;
            lastVehicleYaw = vehicleYaw;
            driveCamPitch = Mathf.Clamp(driveCamPitch, firstPerson ? -70f : -6f, firstPerson ? 70f : 65f);
        }

        private bool TryEnterOwnVehicle()
        {
            if (!hasVehicle || vehicle == null || !vehicle.IsValid) return false;
            Vector3 diff = vehiclePos - playerPos;
            diff.y = 0f;
            float threshold = Mathf.Max(7.5f, vehicle.Length * 0.5f + 3.2f);
            if (diff.magnitude > threshold || Mathf.Abs(vehiclePos.y - playerPos.y) > 4f)
            {
                return false;
            }
            EnterDriving();
            return true;
        }

        private bool TryEnterNearbyVehicle()
        {
            WorldVehicles.Pick pick;
            if (!WorldVehicles.TryFindNearest(playerPos, NearbyVehicleRadius, out pick)) return false;
            return CaptureAndEnterVehicle(pick);
        }

        /// <summary>Takes over a car that already exists in the city and drives it.</summary>
        private bool CaptureAndEnterVehicle(WorldVehicles.Pick pick)
        {
            VehicleRig rig = new VehicleRig(this, pick.info);
            if (!rig.Create())
            {
                rig.Cleanup();
                ShowMessage("Could not use that vehicle.");
                return false;
            }

            Vector3 pos;
            Quaternion rot;
            if (!WorldVehicles.TryCapture(pick, out pos, out rot))
            {
                rig.Cleanup();
                ShowMessage("That vehicle is no longer available.");
                return false;
            }

            if (vehicle != null) vehicle.Cleanup();
            vehicle = rig;
            hasVehicle = true;
            vehiclePos = pos;
            Vector3 fwd = rot * Vector3.forward;
            vehicleYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            vehicleSpeed = 0f;
            vehicleSteer = 0f;
            wheelDistance = 0f;
            vehicleRotation = Quaternion.Euler(0f, vehicleYaw, 0f);
            vehicle.SetVisible(true);
            vehicle.SetTransform(vehiclePos, vehicleRotation);
            vehicle.UpdateVisuals(0f, wheelDistance, 0f, true, true);
            EnterDriving();
            ShowMessage("Driving: " + pick.name);
            Debug.Log("[FreeRoam] Took over " + (pick.parked ? "parked" : "traffic") + " vehicle " + pick.name + " id=" + pick.id);
            return true;
        }

        private void SpawnAndEnterVehicle()
        {
            // Spawn exactly at the character's position (snapped to the ground if airborne).
            Vector3 sp = playerPos;
            Ground.Sample ground = Ground.SampleAt(playerPos.x, playerPos.z, playerPos.y + 1.5f, 2.5f, 3f);
            if (!ground.IsDeepWater) sp.y = ground.height;

            if (vehicle == null)
            {
                vehicle = new VehicleRig(this);
                if (!vehicle.Create())
                {
                    ShowMessage("Could not create a vehicle.");
                    vehicle = null;
                    return;
                }
            }
            hasVehicle = true;
            vehiclePos = sp;
            vehicleYaw = playerYaw;
            vehicleSpeed = 0f;
            vehicleSteer = 0f;
            vehicleRotation = Quaternion.Euler(0f, vehicleYaw, 0f);
            vehicle.SetVisible(true);
            vehicle.SetTransform(vehiclePos, vehicleRotation);
            vehicle.UpdateVisuals(0f, wheelDistance, 0f, true, true);
            EnterDriving();
            ShowMessage("Pickup spawned at your position.");
        }

        private void EnterDriving()
        {
            driving = true;
            if (vehicleAudio == null) vehicleAudio = new VehicleAudio(gameObject);
            vehicleAudio.Start();
            RefreshCharacterVisibility();
            driveCamYaw = vehicleYaw;
            driveCamYawVelocity = 0f;
            lastVehicleYaw = vehicleYaw;
            driveCamPitch = firstPerson ? 0f : 18f;
            lastManualLook = -10f;
            RefreshVehicleVisibility();
            if (vehicle != null)
            {
                vehicle.SetTransform(vehiclePos, vehicleRotation);
            }
        }

        private void LeaveVehicle()
        {
            driving = false;
            if (vehicleAudio != null) vehicleAudio.Stop();
            vehicleSpeed = 0f;
            vehicleSteer = 0f;
            if (vehicle != null)
            {
                vehicle.SetTransform(vehiclePos, Quaternion.Euler(0f, vehicleYaw, 0f));
                vehicle.UpdateVisuals(0f, wheelDistance, 0f, true, true);
            }
            vehicleRotation = Quaternion.Euler(0f, vehicleYaw, 0f);

            // Step out beside the car, trying both sides and then front/back.
            Quaternion yawRot = Quaternion.Euler(0f, vehicleYaw, 0f);
            Vector3 fwd = yawRot * Vector3.forward;
            Vector3 right = yawRot * Vector3.right;
            float side = (vehicle != null ? vehicle.Width : 3.8f) * 0.5f + 1.4f;
            float frontBack = (vehicle != null ? vehicle.Length : 8.8f) * 0.5f + 1.8f;
            Vector3[] candidates =
            {
                vehiclePos - right * side,
                vehiclePos + right * side,
                vehiclePos - fwd * frontBack,
                vehiclePos + fwd * frontBack
            };

            Vector3 chosen = vehiclePos + right * side;
            float chosenY = vehiclePos.y;
            bool found = false;
            for (int i = 0; i < candidates.Length && !found; i++)
            {
                Ground.Sample s = Ground.SampleAt(candidates[i].x, candidates[i].z, vehiclePos.y + 1.5f, 3f, 6f);
                if (s.IsDeepWater) continue;
                if (Mathf.Abs(s.height - vehiclePos.y) > 4f) continue;
                Vector3 testPos = new Vector3(candidates[i].x, s.height, candidates[i].z);
                if (Ground.IsClearOfBuildings(testPos, 0.8f))
                {
                    chosen = testPos;
                    chosenY = s.height;
                    found = true;
                }
            }
            if (!found)
            {
                Ground.Sample s = Ground.SampleAt(chosen.x, chosen.z, vehiclePos.y + 1.5f, 3f, 6f);
                chosen = new Vector3(chosen.x, s.IsDeepWater ? vehiclePos.y : s.height, chosen.z);
                chosenY = chosen.y;
            }

            playerPos = new Vector3(chosen.x, chosenY, chosen.z);
            playerPlanarVel = Vector3.zero;
            playerVerticalVel = 0f;
            playerGrounded = true;
            playerYaw = vehicleYaw;
            cameraYaw = vehicleYaw;
            cameraPitch = firstPerson ? 0f : 14f;

            RefreshCharacterVisibility();
            if (character != null)
            {
                character.UpdateCharacter(playerPos, Quaternion.Euler(0f, playerYaw, 0f), Vector3.zero, true, 0.016f);
            }
            ShowMessage("Parked the car — press Tab or E near it to drive again.");
        }

        // ------------------------------------------------------------------ Cameras

        private void LateUpdate()
        {
            if (!active || gameCamera == null || selectingWaypoint) return;
            gameCamera.nearClipPlane = firstPerson ? 0.05f : 0.15f;
            if (driving)
            {
                UpdateDriveCamera();
            }
            else
            {
                UpdateWalkCamera();
            }
        }

        private void UpdateWalkCamera()
        {
            if (firstPerson)
            {
                float eyeHeight = character != null ? character.Height : 1.8f;
                Vector3 eyePos = playerPos + Vector3.up * (eyeHeight * 0.9f);
                gameCamera.transform.position = eyePos;
                gameCamera.transform.rotation = Quaternion.Euler(cameraPitch, cameraYaw, 0f);
                gameCamera.fieldOfView = 72f;
                return;
            }

            Quaternion rot = Quaternion.Euler(cameraPitch, cameraYaw, 0f);
            float height = character != null ? character.Height : 1.8f;
            Vector3 target = playerPos + Vector3.up * (height * 0.82f);
            float dist = 8.6f * zoom;
            Vector3 pos = target - rot * Vector3.forward * dist;

            float ground = Ground.HeightAt(pos.x, pos.z, pos.y + 6f);
            if (pos.y < ground + 0.8f) pos.y = ground + 0.8f;

            gameCamera.transform.position = pos;
            gameCamera.transform.rotation = rot;
            gameCamera.fieldOfView = 68f;
        }

        private void UpdateDriveCamera()
        {
            if (firstPerson)
            {
                float vw = vehicle != null ? vehicle.Width : 3.8f;
                float vh = vehicle != null ? vehicle.Height : 3.1f;
                float vl = vehicle != null ? vehicle.Length : 8.8f;
                // Driver's view: left-hand side, eye height just ahead of the windscreen base.
                Vector3 local = new Vector3(-vw * 0.16f, vh * 0.74f, vl * 0.18f);
                Vector3 fpPos = vehiclePos + vehicleRotation * local;
                gameCamera.transform.position = fpPos;
                gameCamera.transform.rotation = Quaternion.Euler(driveCamPitch, driveCamYaw, 0f);
                gameCamera.fieldOfView = 72f;
                return;
            }

            Quaternion rot = Quaternion.Euler(driveCamPitch, driveCamYaw, 0f);
            float height = vehicle != null ? vehicle.Height : 3.1f;
            Vector3 target = vehiclePos + Vector3.up * (height * 0.55f + 0.6f);
            float speedFactor = Mathf.Clamp01(Mathf.Abs(vehicleSpeed) / MaxForwardSpeed);
            float dist = Mathf.Lerp(16.5f, 22f, speedFactor) * zoom;
            Vector3 pos = target - rot * Vector3.forward * dist;

            float ground = Ground.HeightAt(pos.x, pos.z, pos.y + 6f);
            if (pos.y < ground + 1.0f) pos.y = ground + 1.0f;

            gameCamera.transform.position = pos;
            gameCamera.transform.rotation = rot;
            gameCamera.fieldOfView = Mathf.Lerp(66f, 74f, speedFactor);
        }

        // ------------------------------------------------------------------ HUD

        private Texture2D MakeTexture(Color color)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }

        private Texture2D MakeRingTexture(int size, float radius, float thickness)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            Color clear = new Color(1f, 1f, 1f, 0f);
            Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                    tex.SetPixel(x, y, Mathf.Abs(d - radius) <= thickness ? Color.white : clear);
                }
            }
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }

        private void EnsureStyles()
        {
            if (panelTexture == null) panelTexture = MakeTexture(new Color(0.05f, 0.06f, 0.09f, 0.72f));
            if (panelStyle != null)
            {
                panelStyle.normal.background = panelTexture;
                return;
            }

            whiteTexture = MakeTexture(Color.white);
            markerTexture = MakeRingTexture(64, 27f, 3f);

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = panelTexture;
            panelStyle.normal.textColor = Color.white;
            panelStyle.border = new RectOffset(0, 0, 0, 0);
            panelStyle.padding = new RectOffset(16, 16, 12, 12);

            titleStyle = new GUIStyle(GUI.skin.label);
            titleStyle.fontSize = 22;
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.normal.textColor = new Color(1f, 0.86f, 0.35f);
            titleStyle.alignment = TextAnchor.UpperLeft;

            textStyle = new GUIStyle(GUI.skin.label);
            textStyle.fontSize = 15;
            textStyle.wordWrap = true;
            textStyle.normal.textColor = new Color(0.92f, 0.94f, 0.97f);
            textStyle.alignment = TextAnchor.UpperLeft;

            speedStyle = new GUIStyle(GUI.skin.label);
            speedStyle.fontSize = 17;
            speedStyle.fontStyle = FontStyle.Bold;
            speedStyle.normal.textColor = new Color(0.65f, 0.93f, 1f);
            speedStyle.alignment = TextAnchor.UpperLeft;

            modeStyle = new GUIStyle(GUI.skin.label);
            modeStyle.fontSize = 26;
            modeStyle.fontStyle = FontStyle.Bold;
            modeStyle.alignment = TextAnchor.MiddleCenter;
            modeStyle.normal.textColor = Color.white;

            smallButtonStyle = new GUIStyle(GUI.skin.button);
            smallButtonStyle.fontSize = 15;
        }

        private void OnGUI()
        {
            if (!active && !selectingStart) return;
            EnsureStyles();

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            float h = Screen.height / scale;

            if (selectingStart)
            {
                DrawStartSelectionGui(w, h);
                return;
            }
            if (selectingWaypoint)
            {
                DrawWaypointSelectionGui(w, h);
                return;
            }

            if (!hudVisible)
            {
                if (vehiclePromptOpen) DrawVehiclePromptGui(w, h);
                return;
            }

            // Controls panel (top-left).
            float panelW = 500f;
            float panelH = driving ? 184f : 212f;
            Rect panel = new Rect(24f, 24f, panelW, panelH);
            GUI.Box(panel, GUIContent.none, panelStyle);
            GUI.Label(new Rect(panel.x + 16f, panel.y + 10f, panelW - 32f, 30f), "FREE ROAM", titleStyle);
            string controls;
            if (driving)
            {
                controls = "W/S  accelerate / brake-reverse     A/D  steer\nSpace  handbrake     R  reset car     V  camera view\nMouse  look around     Wheel  zoom     H  HUD     M  map\nG  waypoint map     Backspace  clear waypoint\nTab  exit car and walk     F5 / Esc  exit Free Roam";
            }
            else
            {
                controls = "WASD  walk     Shift  sprint     Space  jump\nMouse  look around     Wheel  zoom     V  camera view\nTab  drive / summon pickup     E  enter nearest car\nClick a car to drive it     R  reset position\nG  waypoint map     Backspace  clear waypoint\nH  HUD     M  map     F5 / Esc  exit Free Roam";
            }
            GUI.Label(new Rect(panel.x + 16f, panel.y + 42f, panelW - 32f, panelH - 48f), controls, textStyle);

            // Mode / speed panel (bottom-center).
            float modeW = 640f;
            float modeH = 66f;
            Rect modeRect = new Rect(w * 0.5f - modeW * 0.5f, h - modeH - 26f, modeW, modeH);
            GUI.Box(modeRect, GUIContent.none, panelStyle);
            string viewLabel = firstPerson ? "1st person" : "3rd person";
            string modeText;
            if (driving)
            {
                float kmh = Mathf.Abs(vehicleSpeed) * 1.6668f;
                modeText = "DRIVING   " + Mathf.RoundToInt(kmh) + " km/h   |   " + viewLabel;
            }
            else
            {
                modeText = "WALKING   |   " + viewLabel;
            }
            if (hasWaypoint)
            {
                modeText += route != null ? "   |   WP " + Mathf.RoundToInt(routeDistance) + " m" : "   |   WP ?";
            }
            GUI.Label(modeRect, modeText, modeStyle);

            if (radialMap.Visible)
            {
                float mapSize = 220f;
                radialMap.Draw(new Rect(w - mapSize - 24f, h - mapSize - 24f, mapSize, mapSize), driving ? vehicleYaw : cameraYaw);
            }

            // Temporary message toast.
            if (Time.unscaledTime < messageUntil && !string.IsNullOrEmpty(message))
            {
                float toastW = Mathf.Min(w - 80f, 720f);
                Rect toast = new Rect(w * 0.5f - toastW * 0.5f, 110f, toastW, 46f);
                GUI.Box(toast, GUIContent.none, panelStyle);
                GUIStyle centered = new GUIStyle(textStyle);
                centered.alignment = TextAnchor.MiddleCenter;
                centered.fontSize = 17;
                GUI.Label(toast, message, centered);
            }

            if (vehiclePromptOpen)
            {
                DrawVehiclePromptGui(w, h);
            }
        }

        private void DrawVehiclePromptGui(float w, float h)
        {
            float panelW = Mathf.Min(w - 60f, 460f);
            float panelH = 158f;
            Rect panel = new Rect(w * 0.5f - panelW * 0.5f, h * 0.5f - panelH * 0.5f, panelW, panelH);
            GUI.Box(panel, GUIContent.none, panelStyle);
            GUI.Label(new Rect(panel.x + 20f, panel.y + 12f, panelW - 40f, 30f), "VEHICLE", titleStyle);

            GUIStyle centered = new GUIStyle(textStyle);
            centered.alignment = TextAnchor.MiddleCenter;
            centered.fontSize = 18;
            GUI.Label(new Rect(panel.x + 20f, panel.y + 46f, panelW - 40f, 26f), promptPick.name, centered);

            if (GUI.Button(new Rect(panel.x + 20f, panel.y + 82f, panelW - 40f, 34f), "Drive this vehicle  (E)", smallButtonStyle))
            {
                AcceptVehiclePrompt();
                return;
            }
            if (GUI.Button(new Rect(panel.x + 20f, panel.y + 120f, panelW - 40f, 28f), "Cancel  (Esc)", smallButtonStyle))
            {
                CloseVehiclePrompt();
            }
        }

        private void DrawWaypointSelectionGui(float w, float h)
        {
            float panelW = Mathf.Min(w - 60f, 660f);
            float panelH = 118f;
            Rect panel = new Rect(w * 0.5f - panelW * 0.5f, 48f, panelW, panelH);
            GUI.Box(panel, GUIContent.none, panelStyle);
            GUI.Label(new Rect(panel.x + 20f, panel.y + 12f, panelW - 40f, 30f), "FREE ROAM — SET WAYPOINT", titleStyle);

            GUIStyle centered = new GUIStyle(textStyle);
            centered.alignment = TextAnchor.MiddleCenter;
            centered.fontSize = 17;
            GUI.Label(new Rect(panel.x + 20f, panel.y + 46f, panelW - 40f, 60f),
                "Click anywhere on the map to place a waypoint.\nEsc / G returns to Free Roam without changing it.", centered);

            if (Time.unscaledTime < messageUntil && !string.IsNullOrEmpty(message))
            {
                float toastW = Mathf.Min(w - 80f, 520f);
                Rect toast = new Rect(w * 0.5f - toastW * 0.5f, panel.y + panelH + 14f, toastW, 42f);
                GUI.Box(toast, GUIContent.none, panelStyle);
                GUI.Label(toast, message, centered);
            }
        }

        private void DrawStartSelectionGui(float w, float h)
        {
            float panelW = Mathf.Min(w - 60f, 680f);
            float panelH = 132f;
            Rect panel = new Rect(w * 0.5f - panelW * 0.5f, 48f, panelW, panelH);
            GUI.Box(panel, GUIContent.none, panelStyle);
            GUI.Label(new Rect(panel.x + 20f, panel.y + 12f, panelW - 40f, 30f), "FREE ROAM — CHOOSE YOUR STARTING POINT", titleStyle);

            GUIStyle centered = new GUIStyle(textStyle);
            centered.alignment = TextAnchor.MiddleCenter;
            centered.fontSize = 17;
            GUI.Label(new Rect(panel.x + 20f, panel.y + 46f, panelW - 70f, 70f),
                "Left-click on the green marker to start there.\nMove and zoom the camera normally.   Esc / F5 to cancel.", centered);

            DrawStartMarker(w, h);

            if (Time.unscaledTime < messageUntil && !string.IsNullOrEmpty(message))
            {
                float toastW = Mathf.Min(w - 80f, 520f);
                Rect toast = new Rect(w * 0.5f - toastW * 0.5f, panel.y + panelH + 14f, toastW, 42f);
                GUI.Box(toast, GUIContent.none, panelStyle);
                GUI.Label(toast, message, centered);
            }
        }

        private void DrawStartMarker(float w, float h)
        {
            if (whiteTexture == null) return;
            float scale = Mathf.Max(1f, Screen.height / 1080f);

            // Crosshair under the mouse cursor.
            Vector3 mouse = Input.mousePosition;
            float mx = mouse.x / scale;
            float my = (Screen.height - mouse.y) / scale;
            Color old = GUI.color;
            GUI.color = startHoverValid ? new Color(0.35f, 1f, 0.45f, 0.95f) : new Color(1f, 0.4f, 0.35f, 0.9f);
            GUI.DrawTexture(new Rect(mx - 12f, my - 1f, 24f, 2f), whiteTexture);
            GUI.DrawTexture(new Rect(mx - 1f, my - 12f, 2f, 24f), whiteTexture);

            GUIStyle tag = new GUIStyle(textStyle);
            tag.fontSize = 15;
            tag.normal.textColor = GUI.color;
            string label = startHoverValid ? "Click to start here" : "No dry ground here";
            GUI.Label(new Rect(Mathf.Min(mx + 16f, w - 220f), Mathf.Min(my + 10f, h - 30f), 210f, 22f), label, tag);

            // Ground marker projected from the world hit point.
            Camera cam = Camera.main;
            if (startHoverValid && cam != null && markerTexture != null)
            {
                Vector3 sp = cam.WorldToScreenPoint(startHoverPos);
                if (sp.z > 0f)
                {
                    float gx = sp.x / scale;
                    float gy = (Screen.height - sp.y) / scale;
                    GUI.color = new Color(0.35f, 1f, 0.45f, 0.95f);
                    GUI.DrawTexture(new Rect(gx - 32f, gy - 32f, 64f, 64f), markerTexture);
                }
            }
            GUI.color = old;
        }
    }
}
