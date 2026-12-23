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
        private VehicleInfo selectedVehiclePrefab;
        private bool choosingCar;
        private List<VehicleRig.VehicleOption> carOptions;
        private int carPickerIndex;
        private int carPickerScroll;
        private const int CarPickerRows = 10;
        private Vector3 vehiclePos;
        private Quaternion vehicleRotation = Quaternion.identity;
        private float vehicleYaw;
        private float vehicleSpeed;
        private float vehicleSteer; // degrees
        private float wheelDistance;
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
        private float driveCamPitch = 18f;
        private float zoom = 1f;
        private float lastManualLook = -10f;

        // HUD.
        private string message = string.Empty;
        private float messageUntil;
        private GUIStyle panelStyle;
        private GUIStyle titleStyle;
        private GUIStyle textStyle;
        private GUIStyle modeStyle;
        private GUIStyle speedStyle;
        private Texture2D panelTexture;
        private Texture2D rowTexture;
        private Texture2D rowHoverTexture;
        private Texture2D rowSelectedTexture;
        private GUIStyle rowStyle;
        private GUIStyle rowSelectedStyle;
        private GUIStyle smallButtonStyle;
        private GUIStyle hintStyle;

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

            if (choosingCar)
            {
                UpdateCarPickerInput();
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
            if (!Input.GetMouseButtonDown(0)) return;
            if (UIView.HasModalInput() || UIView.HasInputFocus()) return;

            Vector3 mouse = Input.mousePosition;
            // Ignore clicks over the game's bottom toolbar.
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
            bool onRoad;
            Vector3 start = Ground.FindSpawn(hit.x, hit.z, false, out onRoad);
            selectingStart = false;
            Enter(start);
        }

        private void Enter(Vector3 start)
        {
            try
            {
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
                choosingCar = false;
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
            if (active) Exit();
            else if (selectingStart) CancelStartSelection();
        }

        private void Exit()
        {
            if (!active)
            {
                return;
            }
            active = false;
            driving = false;
            choosingCar = false;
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
                hasVehicle = false;

                if (gameCamera != null)
                {
                    gameCamera.rect = savedCamRect;
                    gameCamera.fieldOfView = savedFov;
                    gameCamera.nearClipPlane = savedNear;
                    gameCamera.transform.position = savedCamPos;
                    gameCamera.transform.rotation = savedCamRot;
                }
                if (cameraController != null)
                {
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
            ShowMessage(firstPerson ? "First-person view." : "Third-person view.");
        }

        private void HandleMouseLook()
        {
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

        private void HandleModeKeys()
        {
            if (Input.GetKeyDown(KeyCode.V))
            {
                ToggleCameraView();
                return;
            }
            if (Input.GetKeyDown(KeyCode.C))
            {
                OpenCarPicker();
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
                    if (!TryEnterNearbyVehicle())
                    {
                        SpawnAndEnterVehicle();
                    }
                }
            }
            else if (!driving && Input.GetKeyDown(KeyCode.E))
            {
                if (!TryEnterNearbyVehicle())
                {
                    ShowMessage("No car nearby — press Tab to summon one.");
                }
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

            Ground.Sample sample = Ground.SampleAt(cand.x, cand.z, vehiclePos.y + 1.5f, 3.5f, 7f);
            if (sample.IsDeepWater)
            {
                blocked = true;
            }
            if (!blocked && moveDist > 0.00001f)
            {
                float maxClimb = Mathf.Max(0.5f, moveDist * 0.75f + 0.06f);
                if (sample.height - vehiclePos.y > maxClimb)
                {
                    blocked = true;
                }
                if (vehiclePos.y - sample.height > 3.0f)
                {
                    blocked = true;
                }
            }

            if (blocked)
            {
                // Bounce back slightly and stop.
                vehicleSpeed = -vehicleSpeed * 0.12f;
                sample = Ground.SampleAt(vehiclePos.x, vehiclePos.z, vehiclePos.y + 1.5f, 3.5f, 7f);
            }
            else
            {
                vehiclePos.x = cand.x;
                vehiclePos.z = cand.z;
            }

            float targetY = sample.height;
            if (blocked)
            {
                targetY = vehiclePos.y;
            }
            vehiclePos.y = Mathf.Lerp(vehiclePos.y, targetY, 1f - Mathf.Exp(-16f * dt));

            // Align the car with the surface using four ground samples.
            float halfL = Mathf.Max(2.0f, (vehicle != null ? vehicle.Length : 8.8f) * 0.36f);
            float halfW = Mathf.Max(1.0f, (vehicle != null ? vehicle.Width : 3.8f) * 0.4f);
            Vector3 rightVec = yawRot * Vector3.right;
            float refY = vehiclePos.y + 1.5f;
            float frontH = Ground.HeightAt(vehiclePos.x + fwd.x * halfL, vehiclePos.z + fwd.z * halfL, refY);
            float backH = Ground.HeightAt(vehiclePos.x - fwd.x * halfL, vehiclePos.z - fwd.z * halfL, refY);
            float rightH = Ground.HeightAt(vehiclePos.x + rightVec.x * halfW, vehiclePos.z + rightVec.z * halfW, refY);
            float leftH = Ground.HeightAt(vehiclePos.x - rightVec.x * halfW, vehiclePos.z - rightVec.z * halfW, refY);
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

            // Auto-recenter the chase camera behind the car when the player isn't looking around.
            if (Time.unscaledTime - lastManualLook > 1.2f && speedAbs > 2f)
            {
                float recenterRate = (25f + speedAbs * 0.9f) * Mathf.Clamp01(speedAbs / 8f);
                driveCamYaw = Mathf.MoveTowardsAngle(driveCamYaw, vehicleYaw, recenterRate * dt);
            }
            driveCamPitch = Mathf.Clamp(driveCamPitch, firstPerson ? -70f : -6f, firstPerson ? 70f : 65f);
        }

        private bool TryEnterNearbyVehicle()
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

        private void SpawnAndEnterVehicle()
        {
            // Spawn exactly at the character's position (snapped to the ground if airborne).
            Vector3 sp = playerPos;
            Ground.Sample ground = Ground.SampleAt(playerPos.x, playerPos.z, playerPos.y + 1.5f, 2.5f, 3f);
            if (!ground.IsDeepWater) sp.y = ground.height;

            if (vehicle == null)
            {
                vehicle = new VehicleRig(this, selectedVehiclePrefab);
                if (!vehicle.Create())
                {
                    ShowMessage("Could not create a vehicle.");
                    vehicle = null;
                    return;
                }
            }
            if (selectedVehiclePrefab == null && vehicle.Prefab != null)
            {
                selectedVehiclePrefab = vehicle.Prefab;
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
            ShowMessage("Car spawned at your position.");
        }

        private void OpenCarPicker()
        {
            carOptions = VehicleRig.GetCarOptions();
            if (carOptions == null || carOptions.Count == 0)
            {
                ShowMessage("No drivable vehicles found in the game.");
                return;
            }
            choosingCar = true;
            carPickerIndex = 0;
            carPickerScroll = 0;
            VehicleInfo current = vehicle != null ? vehicle.Prefab : null;
            if (current == null) current = selectedVehiclePrefab;
            if (current != null)
            {
                for (int i = 0; i < carOptions.Count; i++)
                {
                    if (carOptions[i].info == current)
                    {
                        carPickerIndex = i;
                        break;
                    }
                }
            }
            EnsureCarPickerVisible();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            message = string.Empty;
            messageUntil = 0f;
            Debug.Log("[FreeRoam] Car picker opened (" + carOptions.Count + " types).");
        }

        private void CloseCarPicker()
        {
            if (!choosingCar) return;
            choosingCar = false;
            if (active)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void EnsureCarPickerVisible()
        {
            if (carOptions == null || carOptions.Count == 0) return;
            int maxScroll = Mathf.Max(0, carOptions.Count - CarPickerRows);
            carPickerScroll = Mathf.Clamp(carPickerScroll, 0, maxScroll);
            if (carPickerIndex < carPickerScroll) carPickerScroll = carPickerIndex;
            if (carPickerIndex >= carPickerScroll + CarPickerRows) carPickerScroll = carPickerIndex - CarPickerRows + 1;
            carPickerScroll = Mathf.Clamp(carPickerScroll, 0, maxScroll);
        }

        private void MoveCarPicker(int delta)
        {
            if (carOptions == null || carOptions.Count == 0) return;
            carPickerIndex = (carPickerIndex + delta) % carOptions.Count;
            if (carPickerIndex < 0) carPickerIndex += carOptions.Count;
            EnsureCarPickerVisible();
        }

        private void UpdateCarPickerInput()
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.C))
            {
                CloseCarPicker();
                return;
            }
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) MoveCarPicker(-1);
            if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) MoveCarPicker(1);
            if (Input.GetKeyDown(KeyCode.PageUp)) MoveCarPicker(-CarPickerRows);
            if (Input.GetKeyDown(KeyCode.PageDown)) MoveCarPicker(CarPickerRows);
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel > 0.001f) MoveCarPicker(-1);
            else if (wheel < -0.001f) MoveCarPicker(1);
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                CommitCarSelection();
            }
        }

        private void CommitCarSelection()
        {
            if (!choosingCar || carOptions == null || carPickerIndex < 0 || carPickerIndex >= carOptions.Count) return;
            VehicleRig.VehicleOption opt = carOptions[carPickerIndex];
            selectedVehiclePrefab = opt.info;
            bool wasDriving = driving;
            Vector3 pos = wasDriving ? vehiclePos : playerPos;
            float yaw = wasDriving ? vehicleYaw : playerYaw;
            if (!wasDriving)
            {
                Ground.Sample s = Ground.SampleAt(pos.x, pos.z, pos.y + 1.5f, 2.5f, 3f);
                if (!s.IsDeepWater) pos.y = s.height;
            }

            choosingCar = false;
            if (active)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            if (vehicle != null)
            {
                vehicle.Cleanup();
                vehicle = null;
            }
            vehicle = new VehicleRig(this, selectedVehiclePrefab);
            if (!vehicle.Create())
            {
                vehicle = null;
                hasVehicle = false;
                driving = false;
                RefreshCharacterVisibility();
                ShowMessage("Could not create that vehicle.");
                return;
            }
            hasVehicle = true;
            vehiclePos = pos;
            vehicleYaw = yaw;
            vehicleSpeed = 0f;
            vehicleSteer = 0f;
            vehicleRotation = Quaternion.Euler(0f, vehicleYaw, 0f);
            vehicle.SetVisible(true);
            vehicle.SetTransform(vehiclePos, vehicleRotation);
            vehicle.UpdateVisuals(0f, wheelDistance, 0f, true, true);
            EnterDriving();
            ShowMessage("Vehicle: " + opt.displayName);
            Debug.Log("[FreeRoam] Selected car type: " + opt.displayName);
        }

        private void EnterDriving()
        {
            driving = true;
            RefreshCharacterVisibility();
            driveCamYaw = vehicleYaw;
            driveCamPitch = firstPerson ? 0f : 18f;
            lastManualLook = -10f;
            if (vehicle != null)
            {
                vehicle.SetVisible(true);
                vehicle.SetTransform(vehiclePos, vehicleRotation);
            }
        }

        private void LeaveVehicle()
        {
            driving = false;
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
            if (!active || gameCamera == null) return;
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

        private void EnsureStyles()
        {
            if (panelTexture == null) panelTexture = MakeTexture(new Color(0.05f, 0.06f, 0.09f, 0.72f));
            if (panelStyle != null)
            {
                panelStyle.normal.background = panelTexture;
                return;
            }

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

            rowTexture = MakeTexture(new Color(0.14f, 0.16f, 0.21f, 0.95f));
            rowHoverTexture = MakeTexture(new Color(0.22f, 0.27f, 0.36f, 0.98f));
            rowSelectedTexture = MakeTexture(new Color(0.18f, 0.42f, 0.68f, 0.98f));

            rowStyle = new GUIStyle(GUI.skin.button);
            rowStyle.border = new RectOffset(0, 0, 0, 0);
            rowStyle.margin = new RectOffset(0, 0, 0, 0);
            rowStyle.normal.background = rowTexture;
            rowStyle.hover.background = rowHoverTexture;
            rowStyle.active.background = rowSelectedTexture;
            rowStyle.focused.background = rowTexture;
            rowStyle.normal.textColor = new Color(0.92f, 0.94f, 0.97f);
            rowStyle.hover.textColor = Color.white;
            rowStyle.active.textColor = Color.white;
            rowStyle.focused.textColor = new Color(0.92f, 0.94f, 0.97f);
            rowStyle.alignment = TextAnchor.MiddleLeft;
            rowStyle.fontSize = 16;
            rowStyle.padding = new RectOffset(12, 8, 4, 4);

            rowSelectedStyle = new GUIStyle(rowStyle);
            rowSelectedStyle.normal.background = rowSelectedTexture;
            rowSelectedStyle.hover.background = rowSelectedTexture;
            rowSelectedStyle.active.background = rowSelectedTexture;
            rowSelectedStyle.focused.background = rowSelectedTexture;
            rowSelectedStyle.normal.textColor = Color.white;
            rowSelectedStyle.hover.textColor = Color.white;
            rowSelectedStyle.focused.textColor = Color.white;

            smallButtonStyle = new GUIStyle(GUI.skin.button);
            smallButtonStyle.fontSize = 14;

            hintStyle = new GUIStyle(textStyle);
            hintStyle.fontSize = 13;
            hintStyle.alignment = TextAnchor.MiddleCenter;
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

            // Controls panel (top-left).
            float panelW = 500f;
            float panelH = driving ? 156f : 184f;
            Rect panel = new Rect(24f, 24f, panelW, panelH);
            GUI.Box(panel, GUIContent.none, panelStyle);
            GUI.Label(new Rect(panel.x + 16f, panel.y + 10f, panelW - 32f, 30f), "FREE ROAM", titleStyle);
            string controls;
            if (driving)
            {
                controls = "W/S  accelerate / brake-reverse     A/D  steer\nSpace  handbrake     R  reset car     V  camera view\nMouse  look around     Wheel  zoom     C  change car\nTab  exit car and walk     F5 / Esc  exit Free Roam";
            }
            else
            {
                controls = "WASD  walk     Shift  sprint     Space  jump\nMouse  look around     Wheel  zoom     V  camera view\nTab  drive / summon car     E  enter nearby car\nC  choose car type     R  reset position\nF5 / Esc  exit Free Roam";
            }
            GUI.Label(new Rect(panel.x + 16f, panel.y + 42f, panelW - 32f, panelH - 48f), controls, textStyle);

            // Mode / speed panel (bottom-center).
            float modeW = 520f;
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
            GUI.Label(modeRect, modeText, modeStyle);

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

            if (choosingCar)
            {
                DrawCarPickerGui(w, h);
            }
        }

        private void DrawCarPickerGui(float w, float h)
        {
            if (carOptions == null || carOptions.Count == 0) return;

            Color oldColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.75f);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), panelTexture, ScaleMode.StretchToFill, true);
            GUI.color = oldColor;

            float panelW = Mathf.Min(w - 60f, 600f);
            float panelH = 112f + CarPickerRows * 38f + 52f;
            Rect panel = new Rect(w * 0.5f - panelW * 0.5f, h * 0.5f - panelH * 0.5f, panelW, panelH);
            GUI.Box(panel, GUIContent.none, panelStyle);
            GUI.Label(new Rect(panel.x + 20f, panel.y + 12f, panelW - 140f, 30f), "CHOOSE CAR TYPE", titleStyle);
            if (GUI.Button(new Rect(panel.x + panelW - 100f, panel.y + 16f, 80f, 28f), "Cancel", smallButtonStyle))
            {
                CloseCarPicker();
                return;
            }
            GUI.Label(new Rect(panel.x + 20f, panel.y + 48f, panelW - 40f, 22f), "Pick a vehicle from the game:", textStyle);

            float listX = panel.x + 20f;
            float listY = panel.y + 82f;
            float rowW = panelW - 40f;
            float rowH = 34f;
            int end = Mathf.Min(carOptions.Count, carPickerScroll + CarPickerRows);
            for (int i = carPickerScroll; i < end; i++)
            {
                int idx = i;
                VehicleRig.VehicleOption opt = carOptions[i];
                Rect rowRect = new Rect(listX, listY + (i - carPickerScroll) * 38f, rowW, rowH);
                GUIStyle style = idx == carPickerIndex ? rowSelectedStyle : rowStyle;
                string label = (idx + 1) + ".  " + opt.displayName;
                if (GUI.Button(rowRect, label, style))
                {
                    carPickerIndex = idx;
                    CommitCarSelection();
                    return;
                }
            }

            string footer = (carPickerIndex + 1) + " / " + carOptions.Count + "    Up/Down or mouse wheel: browse    Enter: select    Esc / C: cancel";
            GUI.Label(new Rect(panel.x + 20f, panel.y + panelH - 42f, panelW - 40f, 24f), footer, hintStyle);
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
            GUI.Label(new Rect(panel.x + 20f, panel.y + 46f, panelW - 40f, 70f),
                "Left-click anywhere on the map to start there.\nMove and zoom the camera normally.   Esc / F5 to cancel.", centered);

            if (Time.unscaledTime < messageUntil && !string.IsNullOrEmpty(message))
            {
                float toastW = Mathf.Min(w - 80f, 520f);
                Rect toast = new Rect(w * 0.5f - toastW * 0.5f, panel.y + panelH + 14f, toastW, 42f);
                GUI.Box(toast, GUIContent.none, panelStyle);
                GUI.Label(toast, message, centered);
            }
        }
    }
}
