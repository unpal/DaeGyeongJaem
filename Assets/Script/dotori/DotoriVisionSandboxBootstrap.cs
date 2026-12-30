using Cinemachine;
using Fusion;
using Fusion.Sockets;
#if FUSION_WEAVER
using Photon.Voice.Fusion;
#endif
using Script.sound;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// DotoriScene 전용 테스트 부트스트랩.
/// 포탈 자동 타이머 없이 로컬 2클라이언트(Host/Client/Auto) 및 단독 오프라인(Single + 도망자 봇)에서
/// 앉아서 이동 · 소리 노출 · 3D 구 컬러 셰이더 · 포탈 시야 전환을 자유롭게 테스트할 수 있습니다.
/// </summary>
public class DotoriVisionSandboxBootstrap : MonoBehaviour, INetworkRunnerCallbacks
{
    private static readonly ReliableKey ControlKey = ReliableKey.FromInts(0x444F544F, 0x52495431, 0, 1);

    private enum ControlMessage : byte
    {
        RequestTogglePortal = 1,
        RequestSwapRoles = 2,
        RequestResetAll = 3,
        SyncPortalClosed = 10,
        SyncPortalOpened = 11
    }

    private enum BotMode
    {
        Idle,
        Walk,
        Run,
        ReviveOrButton,
        CrouchWalk
    }

    [Header("Spawn")]
    [SerializeField] private NetworkObject playerPrefab;
    [SerializeField] private string sessionName = "DotoriTest";
    [SerializeField] private Vector3 seekerSpawnPosition = new Vector3(0f, 0.2f, 0f);
    [SerializeField] private Vector3 seekerSpawnEuler = Vector3.zero;
    [SerializeField] private Vector3[] runnerSpawnPositions =
    {
        new Vector3(0f, 0.2f, 8f),
        new Vector3(3f, 0.2f, 12f),
        new Vector3(-3f, 0.2f, 12f),
        new Vector3(0f, 0.2f, 16f)
    };

    [Header("Solo Bot Settings")]
    [SerializeField] private float[] botDistancePresets = { 5f, 15f, 25f, 35f };
    [SerializeField] private float botPatrolAmplitude = 3.5f;

    [Header("HUD")]
    [SerializeField] private bool showHud = true;

    private NetworkRunner _runner;
    private GameMode _activeMode;
    private bool _isConnecting;
    private bool _isStarted;
    private bool _portalOpen;
    private string _status = "모드를 선택해 주세요";

    private readonly List<PlayerRef> _joinedPlayers = new();
    private readonly HashSet<NetworkObject> _configuredPlayers = new();

    // Single 모드용 도망자 봇
    private NetworkObject _botObject;
    private PlayerNoise _botNoise;
    private CharacterController _botCc;
    private Animator _botAnimator;
    private Vector3 _botStandingScale = Vector3.one;
    private bool _hasBotStandingScale;
    private BotMode _botMode = BotMode.Idle;
    private int _botPresetIndex = 0;
    private Vector3 _botAnchorPosition = new Vector3(0f, 0.2f, 5f);
    private float _botPatrolPhase;
    private float _botAudioTimer;
    private float _lastInstantNoticeUntil;
    private string _lastInstantNotice = string.Empty;

    private void Start()
    {
        EnsureMainCameraBrain();
        SoundExposureSystem.ResetForNewRound();
        SetCursorLocked(false);
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null)
            return;

        if (!_isStarted && !_isConnecting)
        {
            if (kb.hKey.wasPressedThisFrame) StartSession(GameMode.Host);
            else if (kb.cKey.wasPressedThisFrame) StartSession(GameMode.Client);
            else if (kb.aKey.wasPressedThisFrame) StartSession(GameMode.AutoHostOrClient);
            else if (kb.sKey.wasPressedThisFrame) StartSession(GameMode.Single);
            return;
        }

        if (!_isStarted || _runner == null || !_runner.IsRunning)
            return;

        EnsureAllSpawnedPlayersConfigured();

        if (kb.escapeKey.wasPressedThisFrame)
            SetCursorLocked(Cursor.visible);

        if (kb.pKey.wasPressedThisFrame)
            RequestTogglePortal();

        if (kb.f1Key.wasPressedThisFrame)
            RequestSwapRoles();

        if (kb.rKey.wasPressedThisFrame)
            RequestResetAll();

        if (kb.f11Key.wasPressedThisFrame)
        {
            if (Screen.fullScreen)
                Screen.SetResolution(960, 540, FullScreenMode.Windowed);
            else
                Screen.fullScreenMode = FullScreenMode.FullScreenWindow;
        }

        if (_activeMode == GameMode.Single && _botObject != null && _botObject.IsValid)
        {
            HandleSoloBotHotkeys(kb);
            UpdateSoloBot(Time.deltaTime);
        }
    }

    private void OnDestroy()
    {
        SoundExposureSystem.ResetForNewRound();
        SetCursorLocked(false);
        if (_runner != null && _runner.IsRunning)
            _runner.Shutdown();
    }

    private async void StartSession(GameMode mode)
    {
        if (_isConnecting || _isStarted)
            return;

        if (playerPrefab == null)
        {
            _status = "오류: playerPrefab이 연결되지 않았습니다.";
            Debug.LogError("[DotoriScene] playerPrefab이 비어 있습니다.");
            return;
        }

        _isConnecting = true;
        _activeMode = mode;
        _portalOpen = false;
        SoundExposureSystem.ResetForNewRound();
        _status = $"{mode} 시작 중 ({sessionName})...";

        _runner = GetComponent<NetworkRunner>();
        if (_runner == null)
            _runner = gameObject.AddComponent<NetworkRunner>();
        _runner.ProvideInput = true;

        if (GetComponent<NetworkSceneManagerDefault>() == null)
            gameObject.AddComponent<NetworkSceneManagerDefault>();
        if (GetComponent<NetworkObjectProviderDefault>() == null)
            gameObject.AddComponent<NetworkObjectProviderDefault>();

#if FUSION_WEAVER
        FusionVoiceClient voiceClient = GetComponent<FusionVoiceClient>();
        if (voiceClient == null)
            voiceClient = gameObject.AddComponent<FusionVoiceClient>();
        voiceClient.AutoConnectAndJoin = false;
        voiceClient.PrimaryRecorder = null;
        voiceClient.SpeakerPrefab = null;
        voiceClient.ApplyDontDestroyOnLoad = false;
#endif

        _runner.AddCallbacks(this);

        var args = new StartGameArgs
        {
            GameMode = mode,
            SessionName = string.IsNullOrWhiteSpace(sessionName) ? "DotoriTest" : sessionName.Trim()
        };

        // Editor와 DotoriScene 단독 빌드 간 Scene buildIndex 불일치로 씬이 바뀌지 않도록 args.Scene을 지정하지 않는다.

        StartGameResult result = await _runner.StartGame(args);
        if (this == null)
            return;

        _isConnecting = false;
        if (!result.Ok)
        {
            _status = $"접속 실패: {result.ShutdownReason}";
            Debug.LogError($"[DotoriScene] StartGame 실패: {result.ShutdownReason}");
            return;
        }

        _isStarted = true;
        _status = _runner.IsServer
            ? (_activeMode == GameMode.Single ? "단독 오프라인 (Single)" : $"Host 실행 중 ({args.SessionName})")
            : $"Client 접속됨 ({args.SessionName})";
        SetCursorLocked(true);
    }

    private void RequestTogglePortal()
    {
        if (_runner == null || !_runner.IsRunning)
            return;

        if (_runner.IsServer)
        {
            ApplyPortalStateOnServer(!_portalOpen);
        }
        else
        {
            _runner.SendReliableDataToServer(ControlKey, new[] { (byte)ControlMessage.RequestTogglePortal });
        }
    }

    private void RequestSwapRoles()
    {
        if (_runner == null || !_runner.IsRunning)
            return;

        if (_runner.IsServer)
        {
            SwapRolesOnServer();
        }
        else
        {
            _runner.SendReliableDataToServer(ControlKey, new[] { (byte)ControlMessage.RequestSwapRoles });
        }
    }

    private void RequestResetAll()
    {
        if (_runner == null || !_runner.IsRunning)
            return;

        if (_runner.IsServer)
        {
            ResetAllPlayersOnServer();
        }
        else
        {
            _runner.SendReliableDataToServer(ControlKey, new[] { (byte)ControlMessage.RequestResetAll });
        }
    }

    private void ApplyPortalStateOnServer(bool open)
    {
        _portalOpen = open;
        ApplyPortalStateLocal(open);

        byte msg = (byte)(open ? ControlMessage.SyncPortalOpened : ControlMessage.SyncPortalClosed);
        foreach (PlayerRef player in _runner.ActivePlayers)
        {
            if (player == _runner.LocalPlayer)
                continue;

            _runner.SendReliableDataToPlayer(player, ControlKey, new[] { msg });
        }
    }

    private void ApplyPortalStateLocal(bool open)
    {
        _portalOpen = open;
        if (open)
            SoundExposureSystem.NotifyPortalOpened();
        else
            SoundExposureSystem.NotifyPortalClosed();
    }

    private void SwapRolesOnServer()
    {
        if (_runner == null || !_runner.IsServer)
            return;

        if (_activeMode == GameMode.Single)
        {
            PlayerGameState localState = GetLocalPlayerState();
            if (localState != null)
            {
                bool nextSeeker = !localState.IsSeeker;
                localState.SetSeeker(nextSeeker);
                SoundExposureSystem.ClearActiveExposures();
            }
            return;
        }

        var states = new List<PlayerGameState>();
        foreach (PlayerRef player in _runner.ActivePlayers)
        {
            if (_runner.TryGetPlayerObject(player, out NetworkObject obj) && obj != null)
            {
                PlayerGameState state = obj.GetComponent<PlayerGameState>();
                if (state != null)
                    states.Add(state);
            }
        }

        if (states.Count == 0)
            return;

        int currentSeekerIndex = states.FindIndex(s => s.IsSeeker);
        int nextSeekerIndex = (currentSeekerIndex + 1) % states.Count;

        for (int i = 0; i < states.Count; i++)
            states[i].SetSeeker(i == nextSeekerIndex);

        SoundExposureSystem.ClearActiveExposures();
    }

    private void ResetAllPlayersOnServer()
    {
        if (_runner == null || !_runner.IsServer)
            return;

        ApplyPortalStateOnServer(false);
        int runnerIdx = 0;

        foreach (PlayerRef player in _runner.ActivePlayers)
        {
            if (!_runner.TryGetPlayerObject(player, out NetworkObject obj) || obj == null)
                continue;

            PlayerGameState state = obj.GetComponent<PlayerGameState>();
            PlayerRoundLifecycle lifecycle = obj.GetComponent<PlayerRoundLifecycle>();
            Vector3 pos = (state != null && state.IsSeeker)
                ? seekerSpawnPosition
                : GetRunnerSpawnPosition(runnerIdx++);
            Quaternion rot = (state != null && state.IsSeeker)
                ? Quaternion.Euler(seekerSpawnEuler)
                : Quaternion.LookRotation((seekerSpawnPosition - pos).sqrMagnitude > 0.01f ? (seekerSpawnPosition - pos) : Vector3.back, Vector3.up);

            if (lifecycle != null)
                lifecycle.ResetForRound(pos, rot);
        }

        if (_activeMode == GameMode.Single && _botObject != null && _botObject.IsValid)
        {
            SetBotMode(BotMode.Idle);
            _botPresetIndex = 0;
            MoveBotToPreset(_botPresetIndex);
        }
    }

    private void HandleSoloBotHotkeys(Keyboard kb)
    {
        if (kb.digit2Key.wasPressedThisFrame)
            SetBotMode(_botMode == BotMode.Walk ? BotMode.Idle : BotMode.Walk);
        else if (kb.digit3Key.wasPressedThisFrame)
            SetBotMode(_botMode == BotMode.Run ? BotMode.Idle : BotMode.Run);
        else if (kb.digit4Key.wasPressedThisFrame)
            TriggerBotFallSound();
        else if (kb.digit5Key.wasPressedThisFrame)
            SetBotMode(_botMode == BotMode.ReviveOrButton ? BotMode.Idle : BotMode.ReviveOrButton);
        else if (kb.digit6Key.wasPressedThisFrame)
            SetBotMode(_botMode == BotMode.CrouchWalk ? BotMode.Idle : BotMode.CrouchWalk);
        else if (kb.leftBracketKey.wasPressedThisFrame && botDistancePresets.Length > 0)
        {
            _botPresetIndex = (_botPresetIndex - 1 + botDistancePresets.Length) % botDistancePresets.Length;
            MoveBotToPreset(_botPresetIndex);
        }
        else if (kb.rightBracketKey.wasPressedThisFrame && botDistancePresets.Length > 0)
        {
            _botPresetIndex = (_botPresetIndex + 1) % botDistancePresets.Length;
            MoveBotToPreset(_botPresetIndex);
        }
    }

    private void SetBotMode(BotMode nextMode)
    {
        _botMode = nextMode;
        _botAudioTimer = 0f;

        if (_botNoise != null)
        {
            SoundExposureConfig cfg = SoundExposureSystem.Config;
            _botNoise.SetContinuousSound(SoundSourceCategory.Walk, nextMode == BotMode.Walk, cfg.walkMaxDistance);
            _botNoise.SetContinuousSound(SoundSourceCategory.Run, nextMode == BotMode.Run, cfg.runMaxDistance);
            _botNoise.SetContinuousSound(SoundSourceCategory.Button, nextMode == BotMode.ReviveOrButton, cfg.buttonMaxDistance);
        }

        if (_hasBotStandingScale && _botAnimator != null)
        {
            float scaleY = nextMode == BotMode.CrouchWalk ? _botStandingScale.y * 0.65f : _botStandingScale.y;
            _botAnimator.transform.localScale = new Vector3(_botStandingScale.x, scaleY, _botStandingScale.z);
        }

        if (_botAnimator != null)
        {
            bool moving = nextMode == BotMode.Walk || nextMode == BotMode.Run || nextMode == BotMode.CrouchWalk;
            _botAnimator.SetBool("Walking", moving);
            _botAnimator.SetBool("Running", nextMode == BotMode.Run);
        }
    }

    private void TriggerBotFallSound()
    {
        if (_botObject == null || !_botObject.IsValid)
            return;

        SoundExposureConfig cfg = SoundExposureSystem.Config;
        if (_botNoise != null)
        {
            _botNoise.EmitInstantSound(
                _botObject.transform.position,
                cfg.fallMaxDistance,
                SoundSourceCategory.Fall,
                playAudio: true,
                audioType: Vpx.Land);
        }
        else
        {
            SoundExposureSystem.ReportSound(
                _botObject.transform.position,
                SoundExposureType.Instant,
                cfg.fallMaxDistance,
                followTarget: _botObject.transform,
                sourceId: "Fall",
                isActive: true,
                category: SoundSourceCategory.Fall);
        }

        PlayerGameState local = GetLocalPlayerState();
        float dist = local != null ? Vector3.Distance(local.transform.position, _botObject.transform.position) : 0f;
        float expected = cfg.EvaluateInstantDuration(dist, cfg.fallMaxDistance);
        _lastInstantNotice = $"봇 낙하 소리 발생! 거리 {dist:F1}m → 노출 {expected:F0}초";
        _lastInstantNoticeUntil = Time.time + 4f;
    }

    private void MoveBotToPreset(int presetIndex)
    {
        if (_botObject == null || !_botObject.IsValid || botDistancePresets == null || botDistancePresets.Length == 0)
            return;

        float dist = botDistancePresets[Mathf.Clamp(presetIndex, 0, botDistancePresets.Length - 1)];
        PlayerGameState local = GetLocalPlayerState();
        Vector3 origin = local != null ? local.transform.position : seekerSpawnPosition;
        Vector3 forward = local != null
            ? Vector3.ProjectOnPlane(local.transform.forward, Vector3.up).normalized
            : Vector3.forward;
        if (forward.sqrMagnitude < 0.01f)
            forward = Vector3.forward;

        _botAnchorPosition = new Vector3(origin.x + forward.x * dist, 0.2f, origin.z + forward.z * dist);
        _botPatrolPhase = 0f;
        TeleportBot(_botAnchorPosition);
    }

    private void UpdateSoloBot(float dt)
    {
        if (_botObject == null || !_botObject.IsValid)
            return;

        SoundExposureConfig cfg = SoundExposureSystem.Config;
        float moveSpeed = _botMode switch
        {
            BotMode.Walk => 3.5f,
            BotMode.Run => 7.0f,
            BotMode.CrouchWalk => 2.0f,
            _ => 0f
        };

        if (moveSpeed > 0f)
        {
            _botPatrolPhase += dt * (moveSpeed / Mathf.Max(1f, botPatrolAmplitude));
            float lateral = Mathf.Sin(_botPatrolPhase) * botPatrolAmplitude;
            Vector3 targetPos = _botAnchorPosition + Vector3.right * lateral;
            Vector3 delta = targetPos - _botObject.transform.position;
            delta.y = 0f;

            if (delta.sqrMagnitude > 0.0001f)
            {
                _botObject.transform.rotation = Quaternion.LookRotation(delta.normalized, Vector3.up);
                TeleportBot(new Vector3(targetPos.x, _botAnchorPosition.y, targetPos.z));
            }

            if (_botMode == BotMode.Walk || _botMode == BotMode.Run)
            {
                _botAudioTimer -= dt;
                if (_botAudioTimer <= 0f)
                {
                    _botAudioTimer = _botMode == BotMode.Run ? cfg.runAudioInterval : cfg.walkAudioInterval;
                    _botNoise?.PlayActionAudio(_botMode == BotMode.Run ? Vpx.Run : Vpx.Walk);
                }
            }
        }
    }

    private void TeleportBot(Vector3 pos)
    {
        if (_botObject == null)
            return;

        if (_botCc != null) _botCc.enabled = false;
        _botObject.transform.position = pos;
        Physics.SyncTransforms();
        if (_botCc != null) _botCc.enabled = true;
    }

    private void SpawnSoloBotIfNeeded()
    {
        if (_runner == null || !_runner.IsServer || _activeMode != GameMode.Single || _botObject != null)
            return;

        float initialDist = (botDistancePresets != null && botDistancePresets.Length > 0) ? botDistancePresets[0] : 5f;
        _botAnchorPosition = seekerSpawnPosition + Vector3.forward * initialDist;

        _botObject = _runner.Spawn(
            playerPrefab,
            _botAnchorPosition,
            Quaternion.Euler(0f, 180f, 0f),
            PlayerRef.None);

        PlayerGameState botState = _botObject.GetComponent<PlayerGameState>();
        botState?.SetSeeker(false);

        _botNoise = _botObject.GetComponent<PlayerNoise>();
        _botCc = _botObject.GetComponent<CharacterController>();
        _botAnimator = _botObject.GetComponentInChildren<Animator>(true);
        if (_botAnimator != null)
        {
            _botStandingScale = _botAnimator.transform.localScale;
            _hasBotStandingScale = true;
        }

        if (_botObject.GetComponent<FallDamage>() == null)
            _botObject.gameObject.AddComponent<FallDamage>();

        SetBotMode(BotMode.Idle);
    }

    private void EnsureAllSpawnedPlayersConfigured()
    {
        foreach (PlayerRef player in _runner.ActivePlayers)
        {
            if (!_runner.TryGetPlayerObject(player, out NetworkObject obj) || obj == null)
                continue;

            if (_configuredPlayers.Add(obj))
            {
                if (obj.GetComponent<FallDamage>() == null)
                    obj.gameObject.AddComponent<FallDamage>();
            }
        }
    }

    private Vector3 GetRunnerSpawnPosition(int index)
    {
        if (runnerSpawnPositions == null || runnerSpawnPositions.Length == 0)
            return new Vector3(0f, 0.2f, 8f + index * 3f);

        return runnerSpawnPositions[index % runnerSpawnPositions.Length];
    }

    private PlayerGameState GetLocalPlayerState()
    {
        if (_runner == null || !_runner.IsRunning)
            return null;

        if (_runner.TryGetPlayerObject(_runner.LocalPlayer, out NetworkObject obj) && obj != null)
            return obj.GetComponent<PlayerGameState>();

        return null;
    }

    private float GetNearestOtherPlayerDistance(PlayerGameState local)
    {
        if (local == null)
            return -1f;

        float best = float.MaxValue;
        PlayerGameState[] all = FindObjectsByType<PlayerGameState>(FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            PlayerGameState other = all[i];
            if (other == null || other == local)
                continue;

            float d = Vector3.Distance(local.transform.position, other.transform.position);
            if (d < best)
                best = d;
        }

        return best < float.MaxValue ? best : -1f;
    }

    private static void EnsureMainCameraBrain()
    {
        Camera mainCam = Camera.main;
        if (mainCam != null && mainCam.GetComponent<CinemachineBrain>() == null)
            mainCam.gameObject.AddComponent<CinemachineBrain>();
    }

    private static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    private void OnGUI()
    {
        if (!showHud)
            return;

        if (!_isStarted)
        {
            DrawLauncherUI();
            return;
        }

        DrawActiveHud();
    }

    private void DrawLauncherUI()
    {
        float w = 440f;
        float h = 290f;
        Rect panel = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
        GUI.Box(panel, "DotoriScene — T1 시야 · 소리 노출 · 앉기 테스트");

        float x = panel.x + 20f;
        float y = panel.y + 36f;
        float bw = w - 40f;

        GUI.Label(new Rect(x, y, bw, 22f), $"상태: {_status}");
        y += 28f;

        GUI.Label(new Rect(x, y, 80f, 24f), "방 이름:");
        sessionName = GUI.TextField(new Rect(x + 76f, y, bw - 76f, 24f), sessionName ?? "DotoriTest");
        y += 36f;

        GUI.enabled = !_isConnecting;
        if (GUI.Button(new Rect(x, y, bw, 34f), "[H] Host 시작 (2클라용 · 술래 배정)"))
            StartSession(GameMode.Host);
        y += 40f;

        if (GUI.Button(new Rect(x, y, bw, 34f), "[C] Client 참가 (2클라용 · 도망자 배정)"))
            StartSession(GameMode.Client);
        y += 40f;

        if (GUI.Button(new Rect(x, y, bw, 34f), "[A] 자동 매칭 (먼저 들어오면 술래, 다음은 도망자)"))
            StartSession(GameMode.AutoHostOrClient);
        y += 40f;

        if (GUI.Button(new Rect(x, y, bw, 34f), "[S] 단독 오프라인 테스트 (에디터 1개 · 도망자 봇 포함)"))
            StartSession(GameMode.Single);
        GUI.enabled = true;
    }

    private void DrawActiveHud()
    {
        PlayerGameState local = GetLocalPlayerState();
        Un localUn = local != null ? local.GetComponent<Un>() : null;
        PlayerCondition localCond = local != null ? local.GetComponent<PlayerCondition>() : null;

        bool isSingle = _activeMode == GameMode.Single;
        float boxH = isSingle ? 265f : 190f;
        GUI.Box(new Rect(14f, 14f, 470f, boxH), $"DotoriScene ({_status})");

        float y = 38f;
        string roleText = local == null ? "스폰 대기" : (local.IsSeeker ? "술래 (Seeker)" : "도망자 (Runner)");
        string visionText = SoundExposureSystem.IsPortalOpen ? "포탈 열림 → 일반 시야 (소리 노출 OFF)" : "포탈 전 → 윤곽선 시야 (소리 노출 ON)";
        GUI.Label(new Rect(26f, y, 445f, 22f), $"역할: {roleText}  |  {visionText}");
        y += 22f;

        if (localCond != null && localUn != null)
        {
            string crouchText = localUn.IsCrouchActive ? "앉기 ON (속도 0.5x / 무소음)" : "서기";
            GUI.Label(new Rect(26f, y, 445f, 22f),
                $"스태미나: {localCond.CurrentStamina:F0}/{localCond.CurrentMaxStamina:F0}  |  자세: {crouchText}");
            y += 22f;
        }

        float otherDist = GetNearestOtherPlayerDistance(local);
        if (otherDist >= 0f)
        {
            float instantSec = SoundExposureSystem.Config.EvaluateInstantDuration(otherDist, SoundExposureSystem.Config.fallMaxDistance);
            GUI.Label(new Rect(26f, y, 445f, 22f),
                $"상대 거리: {otherDist:F1}m  |  낙하(순간) 예상 노출: {(instantSec > 0f ? $"{instantSec:F0}초" : "미노출")}");
            y += 22f;
        }

        GUI.Label(new Rect(26f, y, 445f, 22f), "공통: [F1] 역할 전환  [P] 포탈 열림/닫힘  [R] 리셋  [F11] 창모드  [ESC] 커서");
        y += 22f;
        GUI.Label(new Rect(26f, y, 445f, 22f), "도망자: [Ctrl] 앉아서 이동  [Shift] 달리기  [좌클릭] 등반");
        y += 24f;

        if (isSingle)
        {
            GUI.Label(new Rect(26f, y, 445f, 22f), $"봇 현재 행동: {_botMode}");
            y += 22f;
            GUI.Label(new Rect(26f, y, 445f, 22f), "봇 소리: [2] 걷기(10m)  [3] 달리기(20m)  [4] 낙하(30m)  [5] 버튼/소생(20m)");
            y += 22f;
            GUI.Label(new Rect(26f, y, 445f, 22f), "봇 은신/거리: [6] 앉아 이동(노출없음)  [ [ / ] ] 거리 5/15/25/35m 이동");
            y += 22f;
            if (Time.time < _lastInstantNoticeUntil)
                GUI.Label(new Rect(26f, y, 445f, 22f), _lastInstantNotice);
        }
    }

    public void OnPlayerJoined(NetworkRunner runner, PlayerRef player)
    {
        if (!runner.IsServer || playerPrefab == null)
            return;

        if (!_joinedPlayers.Contains(player))
            _joinedPlayers.Add(player);

        if (runner.TryGetPlayerObject(player, out NetworkObject existing) && existing != null)
            return;

        bool assignSeeker = _joinedPlayers.Count == 1;
        Vector3 spawnPos = assignSeeker ? seekerSpawnPosition : GetRunnerSpawnPosition(_joinedPlayers.Count - 2);
        Quaternion spawnRot = assignSeeker
            ? Quaternion.Euler(seekerSpawnEuler)
            : Quaternion.LookRotation((seekerSpawnPosition - spawnPos).sqrMagnitude > 0.01f ? (seekerSpawnPosition - spawnPos) : Vector3.back, Vector3.up);

        NetworkObject spawned = runner.Spawn(playerPrefab, spawnPos, spawnRot, player);
        runner.SetPlayerObject(player, spawned);

        PlayerGameState state = spawned.GetComponent<PlayerGameState>();
        state?.SetSeeker(assignSeeker);

        if (spawned.GetComponent<FallDamage>() == null)
            spawned.gameObject.AddComponent<FallDamage>();

        if (player != runner.LocalPlayer)
        {
            byte portalMsg = (byte)(_portalOpen ? ControlMessage.SyncPortalOpened : ControlMessage.SyncPortalClosed);
            runner.SendReliableDataToPlayer(player, ControlKey, new[] { portalMsg });
        }

        if (_activeMode == GameMode.Single)
            SpawnSoloBotIfNeeded();
    }

    public void OnPlayerLeft(NetworkRunner runner, PlayerRef player)
    {
        _joinedPlayers.Remove(player);
    }

    public void OnInput(NetworkRunner runner, NetworkInput input)
    {
        Un[] players = FindObjectsByType<Un>(FindObjectsSortMode.None);
        for (int i = 0; i < players.Length; i++)
        {
            Un candidate = players[i];
            if (candidate != null && candidate.Object != null && candidate.Object.HasInputAuthority)
            {
                input.Set(candidate.GetNetworkInput());
                return;
            }
        }
    }

    public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ArraySegment<byte> data)
    {
        if (!key.Equals(ControlKey) || data.Array == null || data.Count == 0)
            return;

        ControlMessage msg = (ControlMessage)data.Array[data.Offset];
        switch (msg)
        {
            case ControlMessage.RequestTogglePortal:
                if (runner.IsServer) ApplyPortalStateOnServer(!_portalOpen);
                break;
            case ControlMessage.RequestSwapRoles:
                if (runner.IsServer) SwapRolesOnServer();
                break;
            case ControlMessage.RequestResetAll:
                if (runner.IsServer) ResetAllPlayersOnServer();
                break;
            case ControlMessage.SyncPortalClosed:
                ApplyPortalStateLocal(false);
                break;
            case ControlMessage.SyncPortalOpened:
                ApplyPortalStateLocal(true);
                break;
        }
    }

    public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
    public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason) { }
    public void OnConnectedToServer(NetworkRunner runner) { }
    public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason) { }
    public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
    public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason) { }
    public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message) { }
    public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList) { }
    public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
    public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken) { }
    public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }
    public void OnSceneLoadDone(NetworkRunner runner) { }
    public void OnSceneLoadStart(NetworkRunner runner) { }
    public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
    public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
}
