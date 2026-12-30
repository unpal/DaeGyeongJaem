using System.Collections;
using Fusion;
using Script.dotori;
using Script.UI;
using UnityEngine;

public enum RoundPhase
{
    Starting,       // 게임 시작 전 카운트다운/준비/프롤로그
    Playing,        // 라운드 플레이 중 (보스 등장 후 본격 시작)
    RoundFinished,  // 라운드 종료
    GameFinished    // 전체 매치 종료
}

/// <summary>
/// 게임 내적 시스템: 이번 라운드의 실시간 플레이 판정(탈출/사망) 및 인게임 아나운서/시각 연출을 총괄하는 매니저
/// </summary>
public class GameManager : NetworkBehaviour
{
    [Header("Managers")]
    public PrototypeRoundManager protoRoundManager;
    public SequentialPlayer sequentialPlayer;
    public PortalManager Objectives => sequentialPlayer != null ? sequentialPlayer.portalManager : null;

    private PlayerGameState pendingRoundWinner; // 이번 라운드 1등 탈출자

    [Networked]
    public RoundPhase Phase { get; private set; }

    public override void Spawned()
    {
        if (Object.HasStateAuthority)
        {
            Phase = RoundPhase.Starting;

            if (protoRoundManager == null)
                protoRoundManager = FindFirstObjectByType<PrototypeRoundManager>();

            if (sequentialPlayer == null)
                sequentialPlayer = FindFirstObjectByType<SequentialPlayer>();

            // PrototypeRoundManager calls StartRound directly, exactly once.
        }
    }

    /// <summary>
    /// 라운드가 시작될 때 호출 (프롤로그 및 카운트다운 동안은 Starting 유지)
    /// </summary>
    public void StartRound(bool isFirstRound = false)
    {
        if (!Object.HasStateAuthority)
            return;

        Phase = RoundPhase.Starting;
        pendingRoundWinner = null;

        if (sequentialPlayer != null)
        {
            sequentialPlayer.StartSequence(isFirstRound);
        }
    }

    /// <summary>
    /// 프롤로그와 10초 카운트다운이 끝나고 보스가 등장하며 본격 플레이가 시작될 때 호출
    /// </summary>
    public void OnGameplayStarted()
    {
        if (!Object.HasStateAuthority)
            return;

        Phase = RoundPhase.Playing;
        Objectives?.BeginRound();
        CheckRoundFinished();
    }

    public override void FixedUpdateNetwork()
    {
        if (!Object.HasStateAuthority || Phase != RoundPhase.Playing || Objectives == null)
            return;
        if (Objectives.HasTimedOut || (Objectives.AllButtonsPressed && !Objectives.IsOpen))
            CheckRoundFinished();
    }

    private void OpenPortal()
    {
        if (Objectives == null || !Objectives.TryOpen()) return;
        DialogueController.Instance?.RpcShow("PortalSpawn");
        sequentialPlayer.RpcPlayPortalSpawnSound();
    }

    /// <summary>
    /// 플레이어가 포탈에 도달하여 탈출했을 때 호출
    /// </summary>
    public void ReportPlayerEscaped(PlayerGameState player)
    {
        if (!Object.HasStateAuthority || Phase != RoundPhase.Playing || player == null || player.IsSeeker ||
            !player.IsInPlayground || player.IsDowned || Objectives == null ||
            !Objectives.IsOpen || Objectives.HasTimedOut)
            return;

        player.MarkEscaped();

        // 실시간 탈출 안내 자막 출력 (Phrases.csv의 PlayerEscaped 키 사용)
        if (DialogueController.Instance != null)
        {
            DialogueController.Instance.RpcShow("PlayerEscaped", player.DisplayName.ToString());
        }

        // 가장 먼저 탈출한 플레이어를 라운드 승자로 기록
        if (pendingRoundWinner == null)
        {
            pendingRoundWinner = player;
        }

        CheckRoundFinished();
    }

    public void ReportPlayerDowned(PlayerGameState player)
    {
        if (!Object.HasStateAuthority || Phase != RoundPhase.Playing || player == null ||
            !player.CanBeDowned)
            return;

        player.MarkDowned();
        CheckRoundFinished();
    }

    /// <summary>
    /// 플레이어가 사망했을 때 호출 (소생 불가능한 탈락)
    /// </summary>
    public void ReportPlayerDied(PlayerGameState player)
    {
        if (!Object.HasStateAuthority || Phase != RoundPhase.Playing || player == null ||
            player.IsSeeker || player.IsProtected || !player.IsInPlayground)
            return;

        player.MarkDead();

        // 실시간 탈락 안내 자막 출력 (Phrases.csv의 PlayerDied 키 사용)
        if (DialogueController.Instance != null)
        {
            DialogueController.Instance.RpcShow("PlayerDied", player.DisplayName.ToString());
        }

        CheckRoundFinished();
    }

    /// <summary>
    /// 모든 플레이어의 상태를 검사하여 라운드 종료 여부 판정
    /// </summary>
    public void CheckRoundFinished()
    {
        if (!Object.HasStateAuthority || Phase != RoundPhase.Playing)
            return;

        int active = 0;
        int downed = 0;
        bool expired = Objectives != null && Objectives.HasTimedOut;
        foreach (PlayerRef id in Runner.ActivePlayers)
        {
            if (!Runner.TryGetPlayerObject(id, out var obj) || obj == null) continue;
            var player = obj.GetComponent<PlayerGameState>();
            if (player == null || player.IsSeeker || !player.IsInPlayground) continue;
            if (player.IsDowned) downed++;
            else active++;
            // 제한시간 패배는 무적 여부와 관계없이 잔류한 도망자 전원에게 적용한다.
            if (expired) player.MarkDead();
        }

        switch (RoundRules.Evaluate(active, downed, Objectives != null && Objectives.AllButtonsPressed,
                    Objectives != null && Objectives.IsOpen, expired))
        {
            case RoundRules.Action.OpenPortal:
                OpenPortal();
                break;
            case RoundRules.Action.Finish:
            case RoundRules.Action.Timeout:
                FinishRound();
                break;
        }
    }

    private void FinishRound()
    {
        Phase = RoundPhase.RoundFinished;

        // 1. 진행 중이던 시퀀스(적, 포탈, BGM) 정리
        if (sequentialPlayer != null)
        {
            sequentialPlayer.StopSequence();
        }

        // 2. PrototypeRoundManager가 연결되어 있다면 라운드 결과 데이터 보고
        if (protoRoundManager != null)
        {
            PlayerRef winnerRef = pendingRoundWinner != null ? pendingRoundWinner.Object.InputAuthority : protoRoundManager.Seeker;
            protoRoundManager.EndRound(winnerRef);
        }
        else
        {
            // PrototypeRoundManager 없이 독립 실행되는 경우의 폴백
            StartCoroutine(StandaloneRoundFinishRoutine());
        }
    }

    // ================= 안내 및 시각 연출 (Announcer) =================

    /// <summary>
    /// 라운드 종료 시 승자/생존 결과 메시지 출력
    /// </summary>
    public void ShowRoundResult(PlayerGameState roundWinner)
    {
        if (DialogueController.Instance == null)
            return;

        if (roundWinner != null)
        {
            DialogueController.Instance.RpcShow("RoundWin", roundWinner.DisplayName.ToString());
        }
        else
        {
            DialogueController.Instance.RpcShow("NoSurvivors");
        }
    }

    /// <summary>
    /// 전체 매치 최종 우승 메시지 출력
    /// </summary>
    public void ShowMatchWinner(PlayerGameState finalWinner)
    {
        if (DialogueController.Instance == null || finalWinner == null)
            return;

        Phase = RoundPhase.GameFinished;
        DialogueController.Instance.RpcShow("MatchWin", finalWinner.DisplayName.ToString());
    }

    /// <summary>
    /// PrototypeRoundManager가 없을 때 단독 테스트용 라운드 루틴
    /// </summary>
    private IEnumerator StandaloneRoundFinishRoutine()
    {
        ShowRoundResult(pendingRoundWinner);

        yield return new WaitForSeconds(3f);

        // 플레이어 리셋
        PlayerGameState[] players = FindObjectsByType<PlayerGameState>(FindObjectsSortMode.None);
        foreach (PlayerGameState player in players)
        {
            PlayerRoundLifecycle lifecycle = player.GetComponent<PlayerRoundLifecycle>();
            if (lifecycle != null)
                lifecycle.ResetForRound();
        }

        StartRound(false);
    }
}
