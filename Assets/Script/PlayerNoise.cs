using System.Collections.Generic;
using Fusion;
using Script.sound;
using UnityEngine;

public class PlayerNoise : NetworkBehaviour
{
    private readonly Queue<AudioSource> audioPool = new();
    [SerializeField] private int countSources = 4;

    [Header("Audio Clips (임시 사운드 교체 가능)")]
    [SerializeField] private AudioClip whistleClip;
    [SerializeField] private AudioClip walkClip;
    [SerializeField] private AudioClip runClip;
    [SerializeField] private AudioClip jumpClip;
    [SerializeField] private AudioClip landClip;
    [SerializeField] private AudioClip climbClip;
    [Tooltip("개별 클립이 비어 있을 때 대신 재생할 임시 사운드")]
    [SerializeField] private AudioClip fallbackClip;

    [Header("Audio Tuning")]
    [SerializeField, Range(0f, 1f)] private float walkVolume = 0.45f;
    [SerializeField, Range(0f, 1f)] private float runVolume = 0.85f;
    [SerializeField, Range(0f, 1f)] private float landVolume = 1.0f;
    [SerializeField, Range(0f, 1f)] private float climbVolume = 0.55f;
    [SerializeField, Range(0.5f, 2f)] private float walkPitch = 0.95f;
    [SerializeField, Range(0.5f, 2f)] private float runPitch = 1.15f;
    [SerializeField, Range(0.5f, 2f)] private float landPitch = 0.8f;
    [SerializeField, Range(0.5f, 2f)] private float climbPitch = 1.2f;
    [SerializeField, Min(1f)] private float audioMaxDistance = 30f;

    [Header("Sound Exposure")]
    [SerializeField] private SoundExposureConfig exposureConfig;

    private readonly HashSet<SoundSourceCategory> activeContinuousCategories = new();
    private PlayerGameState gameState;

    private SoundExposureConfig ResolveConfig()
    {
        return exposureConfig != null ? exposureConfig : SoundExposureSystem.Config;
    }

    private AudioClip Matcher(Vpx clip)
    {
        AudioClip matched = clip switch
        {
            Vpx.Whistle => whistleClip,
            Vpx.Walk => walkClip,
            Vpx.Run => runClip,
            Vpx.Jump => jumpClip,
            Vpx.Land => landClip,
            Vpx.Climb => climbClip,
            _ => null
        };

        return matched != null ? matched : fallbackClip;
    }

    public override void Spawned()
    {
        gameState = GetComponent<PlayerGameState>();
        EnsureAudioPool();
    }

    private void Awake()
    {
        gameState = GetComponent<PlayerGameState>();
    }

    private void EnsureAudioPool()
    {
        if (audioPool.Count > 0)
            return;

        int poolSize = Mathf.Max(1, countSources);
        for (int i = 0; i < poolSize; i++)
        {
            var childObj = new GameObject($"AudioSource_{i}");
            childObj.transform.SetParent(transform, false);

            var source = childObj.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1.0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 1f;
            source.maxDistance = audioMaxDistance;

            audioPool.Enqueue(source);
        }
    }

    public void Play(Vpx noiseType)
    {
        if (Object == null || !Object.IsValid)
        {
            PlayAudioInternal(noiseType);
            return;
        }

        if (!HasInputAuthority && !HasStateAuthority)
            return;

        RPC_PlayNoise(noiseType);
    }

    /// <summary>
    /// 순간 소리(예: 낙하)를 4v1 전 클라이언트에 동기화하고 임시 사운드를 재생합니다.
    /// </summary>
    public void EmitInstantSound(
        Vector3 position,
        float maxHearingDistance,
        SoundSourceCategory category,
        bool playAudio = true,
        Vpx audioType = Vpx.Land)
    {
        if (gameState != null && gameState.IsSeeker)
            return;

        if (Object != null && Object.IsValid)
        {
            RPC_ReportSoundExposure(
                position,
                (byte)SoundExposureType.Instant,
                maxHearingDistance,
                (byte)category,
                true,
                playAudio,
                (byte)audioType);
        }
        else
        {
            ApplySoundExposureLocal(position, SoundExposureType.Instant, maxHearingDistance, category, true, playAudio, audioType);
        }
    }

    /// <summary>
    /// 지속 소리(걷기·달리기·등반·소생·버튼 등) 시작/종료를 4v1 전 클라이언트에 동기화합니다.
    /// 상태가 바뀔 때만 RPC를 전송합니다.
    /// </summary>
    public void SetContinuousSound(
        SoundSourceCategory category,
        bool active,
        float maxHearingDistance)
    {
        if (active && gameState != null && gameState.IsSeeker)
            active = false;

        bool wasActive = activeContinuousCategories.Contains(category);
        if (wasActive == active)
            return;

        if (active)
            activeContinuousCategories.Add(category);
        else
            activeContinuousCategories.Remove(category);

        if (Object != null && Object.IsValid)
        {
            RPC_ReportSoundExposure(
                transform.position,
                (byte)SoundExposureType.Continuous,
                maxHearingDistance,
                (byte)category,
                active,
                false,
                (byte)Vpx.Walk);
        }
        else
        {
            ApplySoundExposureLocal(transform.position, SoundExposureType.Continuous, maxHearingDistance, category, active, false, Vpx.Walk);
        }
    }

    /// <summary>
    /// 지속 소리 행동 중 주기적인 임시 발소리/등반음을 전 클라이언트에 재생합니다.
    /// </summary>
    public void PlayActionAudio(Vpx noiseType)
    {
        if (Object != null && Object.IsValid)
            RPC_PlayNoise(noiseType);
        else
            PlayAudioInternal(noiseType);
    }

    public void StopAllContinuousSounds()
    {
        if (activeContinuousCategories.Count > 0)
        {
            var copy = new List<SoundSourceCategory>(activeContinuousCategories);
            for (int i = 0; i < copy.Count; i++)
                SetContinuousSound(copy[i], false, 0f);
        }

        SoundExposureSystem.ClearSoundsForTarget(transform, includeInstant: false);
    }

    public void ResetForNextRound()
    {
        activeContinuousCategories.Clear();
        SoundExposureSystem.ClearSoundsForTarget(transform, includeInstant: true);
    }

    [Rpc(RpcSources.All, RpcTargets.All)]
    private void RPC_PlayNoise(Vpx noiseType)
    {
        PlayAudioInternal(noiseType);
    }

    [Rpc(RpcSources.All, RpcTargets.All)]
    private void RPC_ReportSoundExposure(
        Vector3 position,
        byte exposureType,
        float maxHearingDistance,
        byte category,
        NetworkBool isActive,
        NetworkBool playAudio,
        byte audioType)
    {
        ApplySoundExposureLocal(
            position,
            (SoundExposureType)exposureType,
            maxHearingDistance,
            (SoundSourceCategory)category,
            isActive,
            playAudio,
            (Vpx)audioType);
    }

    private void ApplySoundExposureLocal(
        Vector3 position,
        SoundExposureType type,
        float maxHearingDistance,
        SoundSourceCategory category,
        bool isActive,
        bool playAudio,
        Vpx audioType)
    {
        if (playAudio)
            PlayAudioInternal(audioType);

        if (gameState != null && gameState.IsSeeker)
            return;

        if (exposureConfig != null)
            SoundExposureSystem.SetConfigOverride(exposureConfig);

        SoundExposureSystem.ReportSound(
            position,
            type,
            maxHearingDistance,
            followTarget: transform,
            sourceId: category.ToString(),
            isActive: isActive,
            category: category);
    }

    private void PlayAudioInternal(Vpx noiseType)
    {
        EnsureAudioPool();
        if (audioPool.Count == 0)
            return;

        AudioClip clip = Matcher(noiseType);
        if (clip == null)
            return;

        var audioSource = audioPool.Dequeue();
        audioPool.Enqueue(audioSource);

        audioSource.maxDistance = audioMaxDistance;
        audioSource.volume = GetVolume(noiseType);
        audioSource.pitch = GetPitch(noiseType);
        audioSource.clip = clip;
        audioSource.Play();
    }

    private float GetVolume(Vpx noiseType)
    {
        return noiseType switch
        {
            Vpx.Walk => walkVolume,
            Vpx.Run => runVolume,
            Vpx.Land => landVolume,
            Vpx.Climb => climbVolume,
            _ => 0.8f
        };
    }

    private float GetPitch(Vpx noiseType)
    {
        return noiseType switch
        {
            Vpx.Walk => walkPitch,
            Vpx.Run => runPitch,
            Vpx.Land => landPitch,
            Vpx.Climb => climbPitch,
            _ => 1f
        };
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        activeContinuousCategories.Clear();
        SoundExposureSystem.ClearSoundsForTarget(transform, includeInstant: true);
    }

    private void OnDisable()
    {
        SoundExposureSystem.ClearSoundsForTarget(transform, includeInstant: false);
    }
}