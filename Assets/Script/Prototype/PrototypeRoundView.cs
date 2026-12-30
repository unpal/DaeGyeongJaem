using Cinemachine;
using Fusion;
using System.Collections.Generic;
using Script.UI;
using UnityEngine;
using UnityEngine.InputSystem;

public class PrototypeRoundView : MonoBehaviour
{
    private PrototypeRoundManager manager;
    private GameObject portal;
    private GUIStyle titleStyle;
    private GUIStyle rowStyle;
    private NetworkObject configuredCameraOwner;
    private readonly HashSet<NetworkObject> damageConfiguredPlayers = new();
    private readonly List<PlayerGameState> evaderStates = new();
    private bool wasReviving;

    private void Awake()
    {
        manager = GetComponent<PrototypeRoundManager>();
        //BuildWorld();
    }

    private void Update()
    {
        if (Application.isFocused && !PrototypeSettingsPanel.IsOpen &&
            (Cursor.visible || Cursor.lockState != CursorLockMode.Locked))
        {
            bool clicked = (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) ||
                Input.GetMouseButtonDown(0);
            if (clicked)
                SetCursorLocked(true);
        }

        if (manager == null || manager.Object == null)
            return;

        if (portal != null)
            portal.SetActive(manager.Phase == PrototypeRoundPhase.Playing);

        EnsurePlayerDamageComponents();

        NetworkRunner runner = manager.Runner;
        if (!runner.TryGetPlayerObject(runner.LocalPlayer, out NetworkObject localObject) ||
            localObject == null)
            return;

        PlayerGameState state = localObject.GetComponent<PlayerGameState>();
        PlayerMove move = localObject.GetComponent<PlayerMove>();
        PlayerCondition condition = localObject.GetComponent<PlayerCondition>();

        if (configuredCameraOwner != localObject)
            ConfigureFirstPersonCamera(localObject);

        if (state != null && move != null && move.isPlayerInput())
            move.PlayerInputSetting(state.IsInPlayground && manager.Phase == PrototypeRoundPhase.Playing);
        
        if (!InGameUIManager.Instance) return;

        bool isSeeker = state != null && state.IsSeeker;
        InGameUIManager.Instance.SetRoleUI(isSeeker);

        // #1 스태미나 (술래·도망자 공용)
        if (condition)
            InGameUIManager.Instance.SetStamina(condition.CurrentStamina, condition.CurrentMaxStamina);

        // #2 Draw Player State (도망자 전용: 술래 제외, 0번부터 순차 매핑)
        if (!isSeeker && manager && manager.Runner)
        {
            evaderStates.Clear();
            foreach (var playerRef in manager.Runner.ActivePlayers)
            {
                PlayerGameState targetState = manager.GetPlayerState(playerRef);
                if (!targetState || targetState.IsSeeker) continue;
                evaderStates.Add(targetState);
            }

            evaderStates.Sort((a, b) => a.SortNum.CompareTo(b.SortNum));
            InGameUIManager.Instance.Init(evaderStates.Count);

            for (int i = 0; i < evaderStates.Count; i++)
            {
                PlayerGameState targetState = evaderStates[i];
                int statusIndex = targetState.IsDead ? 1
                    : targetState.IsDowned ? 2
                    : targetState.HasEscaped ? 3
                    : 0;
                InGameUIManager.Instance.SetMemberState(i, statusIndex);
            }
        }

        // #3 아이템 슬롯 (도망자 전용)
        if (!isSeeker)
        {
            PlayerInventory inventory = localObject.GetComponent<PlayerInventory>();
            if (inventory != null)
                InGameUIManager.Instance.UpdateItemSlots(inventory.Items, inventory.SelectedSlot);
            else
                InGameUIManager.Instance.UpdateItemSlots(null, -1);
            Un inputOwner = localObject.GetComponent<Un>();
            if (inputOwner != null && inputOwner.ItemInput != null)
            {
                bool reviveSelected = inventory != null && inventory.SelectedSlot >= 0 &&
                    inventory.SelectedSlot < inventory.Items.Count && inventory.Items[inventory.SelectedSlot].ItemName == "ReviveItem";
                InGameUIManager.Instance.SetItemKeyGuideBindings(
                    (reviveSelected ? inputOwner.ItemInput.Revive : inputOwner.ItemInput.Use).GetBindingDisplayString(0),
                    inputOwner.ItemInput.Drop.GetBindingDisplayString(0),
                    inputOwner.ItemInput.Throw.GetBindingDisplayString(0));
            }
            if (state != null && (!state.IsInPlayground || state.IsDowned))
            {
                InGameUIManager.Instance.SetItemKeyGuideVisible(false);
                InGameUIManager.Instance.SetCrosshairVisible(false);
            }
        }

        // #4 소생 하트 (도망자 전용)
        if (isSeeker)
        {
            if (wasReviving)
            {
                InGameUIManager.Instance.HideRevive();
                wasReviving = false;
            }
            return;
        }

        float currentReviveProgress = -1f;

        // 내가 다른 플레이어를 소생 중일 때
        if (condition != null && condition.ReviveTarget != null)
        {
            currentReviveProgress = condition.ReviveProgress;
        }
        // 다른 플레이어가 나를 소생 중일 때
        else if (manager != null && manager.Runner != null)
        {
            foreach (var playerRef in manager.Runner.ActivePlayers)
            {
                if (playerRef == manager.Runner.LocalPlayer) continue;

                PlayerGameState otherState = manager.GetPlayerState(playerRef);
                if (!otherState) continue;

                PlayerCondition otherCondition = otherState.GetComponent<PlayerCondition>();
                if (otherCondition != null && otherCondition.ReviveTarget == localObject)
                {
                    currentReviveProgress = otherCondition.ReviveProgress;
                    break;
                }
            }
        }

        if (currentReviveProgress >= 0f)
        {
            InGameUIManager.Instance.SetReviveProgress(currentReviveProgress);
            wasReviving = true;
        }
        else if (wasReviving)
        {
            InGameUIManager.Instance.CancelRevive();
            wasReviving = false;
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && !PrototypeSettingsPanel.IsOpen)
            SetCursorLocked(true);
    }

    private static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    private void ConfigureFirstPersonCamera(NetworkObject localPlayer)
    {
        configuredCameraOwner = localPlayer;

        Camera mainCamera = Camera.main;
        if (mainCamera != null && mainCamera.GetComponent<CinemachineBrain>() == null)
            mainCamera.gameObject.AddComponent<CinemachineBrain>();

        Un movement = localPlayer.GetComponent<Un>();
        CinemachineVirtualCamera virtualCamera = movement != null ? movement.PlayerCamera : null;

        if (virtualCamera == null)
        {
            Transform legacyCameraTransform = localPlayer.transform.Find("CameraLook/Virtual Camera");
            if (legacyCameraTransform != null)
                virtualCamera = legacyCameraTransform.GetComponent<CinemachineVirtualCamera>();
        }

        if (virtualCamera == null)
            virtualCamera = localPlayer.GetComponentInChildren<CinemachineVirtualCamera>(true);

        if (virtualCamera != null)
        {
            CameraMove oldCameraMove = virtualCamera.GetComponent<CameraMove>();
            if (oldCameraMove != null)
                oldCameraMove.enabled = false;

            if (movement == null)
            {
                Transform cameraLook = localPlayer.transform.Find("CameraLook");
                if (cameraLook != null)
                    cameraLook.localPosition = new Vector3(0f, 1.6f, 0f);
                virtualCamera.transform.localPosition = Vector3.zero;
                virtualCamera.transform.localRotation = Quaternion.identity;
            }

            virtualCamera.Priority = 100;
            virtualCamera.m_Lens.FieldOfView = 60f;
            virtualCamera.m_Lens.NearClipPlane = 0.25f;
        }
        else
        {
            Debug.LogWarning("[Prototype] 로컬 플레이어의 Virtual Camera를 찾지 못했습니다.");
        }

        foreach (Renderer bodyRenderer in localPlayer.GetComponentsInChildren<Renderer>(true))
            bodyRenderer.enabled = true;

        if (Application.isFocused && !PrototypeSettingsPanel.IsOpen)
            SetCursorLocked(true);
    }

    //private void BuildWorld()
    //{
    //    GameObject floor = CreateCube("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(28f, 1f, 28f), new Color(0.16f, 0.2f, 0.24f));
    //    floor.tag = "Ground";

    //    int wallLayer = LayerMask.NameToLayer("Wall");
    //    CreateCube("WallNorth", new Vector3(0f, 2f, 14f), new Vector3(29f, 5f, 1f), Color.gray).layer = wallLayer;
    //    CreateCube("WallSouth", new Vector3(0f, 2f, -14f), new Vector3(29f, 5f, 1f), Color.gray).layer = wallLayer;
    //    CreateCube("WallEast", new Vector3(14f, 2f, 0f), new Vector3(1f, 5f, 29f), Color.gray).layer = wallLayer;
    //    CreateCube("WallWest", new Vector3(-14f, 2f, 0f), new Vector3(1f, 5f, 29f), Color.gray).layer = wallLayer;
    //    CreateCube("CenterObstacle", new Vector3(0f, 1f, 0f), new Vector3(5f, 2f, 5f), new Color(0.3f, 0.32f, 0.36f)).layer = wallLayer;

    //    GameObject lava = CreateCube("LavaDamageTest", new Vector3(8f, 0.15f, 0f), new Vector3(5f, 0.3f, 5f), new Color(1f, 0.2f, 0.02f, 0.9f));
    //    lava.GetComponent<Collider>().isTrigger = true;
    //    LavaBurn lavaBurn = lava.AddComponent<LavaBurn>();
    //    lavaBurn.tickInterval = 0.5f;
    //    lavaBurn.burnDamage = 10f;

    //    GameObject platform = CreateCube("FallDamagePlatform", new Vector3(-8f, 5f, 0f), new Vector3(6f, 0.5f, 6f), new Color(0.45f, 0.3f, 0.2f));
    //    platform.tag = "Ground";
    //    platform.layer = wallLayer;
    //    for (int i = 0; i < 5; i++)
    //    {
    //        GameObject step = CreateCube(
    //            $"FallTestStep{i + 1}",
    //            new Vector3(-3.5f - i, 0.5f + i, 4.5f),
    //            new Vector3(2f, 1f, 2f),
    //            new Color(0.4f, 0.28f, 0.18f));
    //        step.tag = "Ground";
    //        step.layer = wallLayer;
    //    }

    //    portal = CreateZone("EscapePortal", new Vector3(0f, 1.5f, 11.5f), new Vector3(4f, 3f, 1f), PrototypeZoneType.Escape, new Color(0.1f, 0.9f, 0.8f, 0.65f));
    //    CreateZone("EliminationZone", new Vector3(0f, 0.05f, -11f), new Vector3(9f, 0.1f, 4f), PrototypeZoneType.Eliminate, new Color(0.9f, 0.12f, 0.08f, 0.75f));
    //}

    private void EnsurePlayerDamageComponents()
    {
        foreach (PlayerRef playerRef in manager.Runner.ActivePlayers)
        {
            if (!manager.Runner.TryGetPlayerObject(playerRef, out NetworkObject playerObject) ||
                playerObject == null || damageConfiguredPlayers.Contains(playerObject))
                continue;

            damageConfiguredPlayers.Add(playerObject);
            FallDamage fallDamage = playerObject.GetComponent<FallDamage>();
            if (fallDamage == null)
                fallDamage = playerObject.gameObject.AddComponent<FallDamage>();
        }
    }

    private GameObject CreateCube(string name, Vector3 position, Vector3 scale, Color color)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.SetPositionAndRotation(position, Quaternion.identity);
        cube.transform.localScale = scale;
        cube.GetComponent<Renderer>().material.color = color;
        return cube;
    }

    //private GameObject CreateZone(string name, Vector3 position, Vector3 scale, PrototypeZoneType type, Color color)
    //{
    //    GameObject zone = CreateCube(name, position, scale, color);
    //    zone.GetComponent<Collider>().isTrigger = true;
    //    PrototypeRoundZone component = zone.AddComponent<PrototypeRoundZone>();
    //    component.Initialize(manager, type);
    //    return zone;
    //}

    private void OnGUI()
    {
        if (manager == null || manager.Object == null)
            return;

        titleStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
        rowStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 18, normal = { textColor = Color.white } };

        /* Canvas 기반의 UI로 교체
        GUI.Box(new Rect(15, 15, 315, 55 + CountPlayers() * 32), $"ROUND {manager.RoundNumber}");
        int row = 0;
        foreach (PlayerRef playerRef in manager.Runner.ActivePlayers)
        {
            PlayerGameState state = manager.GetPlayerState(playerRef);
            if (state == null) continue;
            string status = state.IsSeeker ? "술래" : state.HasEscaped ? "탈출/관전" : state.IsDead ? "탈락/관전" : "도망자";
            string crowns = new string('★', Mathf.Clamp(state.Crowns, 0, 2));
            GUI.Label(new Rect(30, 48 + state.SortNum * 32, 285, 30), $"{state.DisplayName}  {status}  {crowns}", rowStyle);
            row++;
        }
        */

        string center = GetCenterMessage();
        if (!string.IsNullOrEmpty(center))
            GUI.Label(new Rect(Screen.width / 2f - 280f, 35f, 560f, 60f), center, titleStyle);

        // DrawLocalStamina(); Canvas 기반의 UI로 교체
    }

    private void DrawLocalStamina()
    {
        if (!manager.Runner.TryGetPlayerObject(
                manager.Runner.LocalPlayer,
                out NetworkObject localObject) ||
            localObject == null)
            return;

        PlayerGameState state = localObject.GetComponent<PlayerGameState>();
        PlayerCondition condition = localObject.GetComponent<PlayerCondition>();

        //여기 수정했어요. 죽으면 스테미나 ui 안보이게 바꿈
        /*
        if (state == null || condition == null || condition.BaseMaxStamina <= 0f)
            return;
        */
        if (state == null ||
            !state.IsInPlayground ||
            condition == null ||
            condition.BaseMaxStamina <= 0f) // Nullref 방지용 2개 검사랑 isdead 검사. + 아래코드에서 basemaxstamina 를 나누기때문이 0나누기 제외용
            return;

        float width = 320f;
        float baseMaximum = condition.BaseMaxStamina;
        //수정
        float available = Mathf.Clamp(condition.CurrentStamina, 0f, baseMaximum);
        float lavaDamage = Mathf.Clamp(condition.TemporaryDamage, 0f, baseMaximum);
        float fallDamage = Mathf.Clamp(condition.PermanentDamage, 0f, baseMaximum - lavaDamage);
        //수정
        float usableMaximum = Mathf.Max(0f, baseMaximum - lavaDamage - fallDamage);
        //이것도 ui에 쓸거.
        float spent = Mathf.Max(0f, usableMaximum - available);
        Rect background = new Rect(
            Screen.width / 2f - width / 2f,
            Screen.height - 55f,
            width,
            24f);

        GUI.color = new Color(0f, 0f, 0f, 0.75f);
        GUI.Box(background, GUIContent.none);

        Rect inner = new Rect(
            background.x + 3f,
            background.y + 3f,
            background.width - 6f,
            background.height - 6f);

        //추가추가추가
        float cursor = inner.x;
        DrawStaminaSegment(inner, ref cursor, available / baseMaximum,
            new Color(0.2f, 0.85f, 0.35f, 1f));
        DrawStaminaSegment(inner, ref cursor, spent / baseMaximum,
            new Color(0.22f, 0.24f, 0.28f, 1f));
        DrawStaminaSegment(inner, ref cursor, lavaDamage / baseMaximum,
            new Color(1f, 0.38f, 0.04f, 1f));
        DrawStaminaSegment(inner, ref cursor, fallDamage / baseMaximum,
            new Color(0.55f, 0.03f, 0.04f, 1f));
        //여기까지.. 프로토타입용 stacked bar

        GUI.color = Color.white;
        GUI.Label(new Rect(background.x, background.y - 25f, width, 24f),
            $"STAMINA {Mathf.CeilToInt(condition.CurrentStamina)} / " +
            $"{Mathf.CeilToInt(condition.CurrentMaxStamina)}  " +
            $"LAVA {Mathf.CeilToInt(lavaDamage)}  FALL {Mathf.CeilToInt(fallDamage)}");
    }

    //stacked bar로 분할해서 보여주기 기능
    private static void DrawStaminaSegment(
        Rect bar,
        ref float cursor,
        float ratio,
        Color color)
    {
        float segmentWidth = bar.width * Mathf.Clamp01(ratio); // 각각이 어느정도 비율로 보여질지.
        if (segmentWidth <= 0f)
            return;

        const float separatorWidth = 1f;
        float visibleWidth = Mathf.Max(0f, segmentWidth - separatorWidth);

        GUI.color = color;
        GUI.DrawTexture(
            new Rect(cursor, bar.y, visibleWidth, bar.height),
            Texture2D.whiteTexture,
            ScaleMode.StretchToFill);
        GUI.color = Color.white;
        cursor += segmentWidth;
    }

    private int CountPlayers()
    {
        int count = 0;
        foreach (PlayerRef ignored in manager.Runner.ActivePlayers)
            count++;
        return count;
    }

    private string GetCenterMessage()
    {
        switch (manager.Phase)
        {
            case PrototypeRoundPhase.Starting:
                float remaining = manager.PhaseTimer.RemainingTime(manager.Runner) ?? 0f;
                return $"라운드 시작 {Mathf.CeilToInt(remaining)}";
            case PrototypeRoundPhase.RoundEnding:
                if (manager.PendingRoundWinner == PlayerRef.None)
                    return "전원 탈락 - 왕관 지급 없음";
                PlayerGameState roundWinner = manager.GetPlayerState(manager.PendingRoundWinner);
                return roundWinner == null ? "라운드 종료" : $"{roundWinner.DisplayName} + ★";
            case PrototypeRoundPhase.MatchEnding:
                PlayerGameState finalWinner = manager.GetPlayerState(manager.FinalWinner);
                return finalWinner == null ? "경기 종료" : $"{finalWinner.DisplayName} 님 승리!";
            default:
                return string.Empty;
        }
    }
}



