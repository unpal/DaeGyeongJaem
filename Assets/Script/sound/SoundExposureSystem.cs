using System;
using System.Collections.Generic;
using UnityEngine;

public enum SoundExposureType : byte
{
    Instant = 0,
    Continuous = 1
}

public enum SoundSourceCategory : byte
{
    Custom = 0,
    Fall = 1,
    Run = 2,
    Walk = 3,
    Climb = 4,
    Revive = 5,
    Button = 6,
    Voice = 7,
    Item = 8,
    Fart = 9
}

public readonly struct SoundExposureEvent
{
    public readonly Vector3 Position;
    public readonly SoundExposureType Type;
    public readonly float MaxHearingDistance;
    public readonly Transform FollowTarget;
    public readonly string SourceId;
    public readonly bool IsActive;
    public readonly SoundSourceCategory Category;

    public SoundExposureEvent(
        Vector3 position,
        SoundExposureType type,
        float maxHearingDistance,
        Transform followTarget,
        string sourceId,
        bool isActive,
        SoundSourceCategory category)
    {
        Position = position;
        Type = type;
        MaxHearingDistance = maxHearingDistance;
        FollowTarget = followTarget;
        SourceId = sourceId;
        IsActive = isActive;
        Category = category;
    }
}

/// <summary>
/// 도망자 소리 노출 및 포탈 기반 술래 시야 전환 상태를 관리하는 중앙 시스템.
/// 민현 님(소생·버튼·포탈), 서진 님(4v1 동기화·T2 보이스) 등 외부 작업에서
/// 단일 공용 함수 ReportSound(...) 및 NotifyPortalOpened()를 호출해 연동할 수 있습니다.
/// </summary>
public static class SoundExposureSystem
{
    public const int MaxShaderRevealZones = 16;

    private struct InstantEntry
    {
        public Vector3 Position;
        public Transform FollowTarget;
        public string SourceId;
        public SoundSourceCategory Category;
        public float ExpiresAt;
        public float RevealRadiusOverride;
    }

    private struct ContinuousEntry
    {
        public Vector3 Position;
        public Transform FollowTarget;
        public string SourceId;
        public SoundSourceCategory Category;
        public float MaxHearingDistance;
        public float RevealRadiusOverride;
    }

    private static readonly List<InstantEntry> InstantEntries = new();
    private static readonly List<ContinuousEntry> ContinuousEntries = new();

    private static SoundExposureConfig _config;
    private static SoundExposureConfig _fallbackConfig;
    private static Transform _registeredSeeker;

    public static bool IsPortalOpen { get; private set; }
    public static event Action<bool> OnPortalStateChanged;
    public static event Action<SoundExposureEvent> OnSoundReported;

    public static SoundExposureConfig Config
    {
        get
        {
            if (_config != null)
                return _config;

            _config = Resources.Load<SoundExposureConfig>("SoundExposureConfig");
            if (_config != null)
                return _config;

            if (_fallbackConfig == null)
                _fallbackConfig = ScriptableObject.CreateInstance<SoundExposureConfig>();

            return _fallbackConfig;
        }
    }

    public static void SetConfigOverride(SoundExposureConfig configOverride)
    {
        _config = configOverride;
    }

    public static void RegisterSeeker(Transform seekerTransform)
    {
        _registeredSeeker = seekerTransform;
    }

    public static void UnregisterSeeker(Transform seekerTransform)
    {
        if (_registeredSeeker == seekerTransform)
            _registeredSeeker = null;
    }

    /// <summary>
    /// [공용 함수] 도망자가 소리를 낼 때 호출합니다.
    /// - Instant(순간 소리): 호출 시점 술래와의 거리를 계산해 거리 구간표 시간만큼 노출
    /// - Continuous(지속 소리): isActive=true인 동안 술래가 maxHearingDistance 이내이면 노출, isActive=false로 종료
    /// </summary>
    public static void ReportSound(
        Vector3 position,
        SoundExposureType type,
        float maxHearingDistance,
        Transform followTarget = null,
        string sourceId = null,
        bool isActive = true,
        SoundSourceCategory category = SoundSourceCategory.Custom,
        float revealRadiusOverride = -1f)
    {
        Vector3 seekerPos = ResolveSeekerPosition();
        ReportSoundAtTime(
            position,
            type,
            maxHearingDistance,
            seekerPos,
            Time.time,
            followTarget,
            sourceId,
            isActive,
            category,
            revealRadiusOverride);
    }

    /// <summary>
    /// 지속 소리 종료용 편의 함수. 내부적으로 ReportSound(..., isActive: false)를 호출합니다.
    /// </summary>
    public static void StopSound(
        Transform followTarget,
        string sourceId = null,
        SoundSourceCategory category = SoundSourceCategory.Custom)
    {
        Vector3 pos = followTarget != null ? followTarget.position : Vector3.zero;
        ReportSound(pos, SoundExposureType.Continuous, 0f, followTarget, sourceId, isActive: false, category: category);
    }

    /// <summary>
    /// 특정 대상의 모든 지속 소리(및 선택적으로 순간 소리)를 정리합니다.
    /// </summary>
    public static void ClearSoundsForTarget(Transform followTarget, bool includeInstant = false)
    {
        if (followTarget == null)
            return;

        for (int i = ContinuousEntries.Count - 1; i >= 0; i--)
        {
            if (ContinuousEntries[i].FollowTarget == followTarget)
                ContinuousEntries.RemoveAt(i);
        }

        if (!includeInstant)
            return;

        for (int i = InstantEntries.Count - 1; i >= 0; i--)
        {
            if (InstantEntries[i].FollowTarget == followTarget)
                InstantEntries.RemoveAt(i);
        }
    }

    /// <summary>
    /// [공용 신호] 포탈이 열릴 때 호출합니다. (민현 님 포탈 로직 / PortalManager 연동)
    /// 술래를 즉시 일반 시야로 전환하고 소리 노출을 끕니다.
    /// </summary>
    public static void NotifyPortalOpened()
    {
        ClearActiveExposures();
        if (IsPortalOpen)
            return;

        IsPortalOpen = true;
        OnPortalStateChanged?.Invoke(true);
    }

    /// <summary>
    /// [공용 신호] 새 라운드 시작 또는 포탈 비활성화 시 호출합니다.
    /// 술래를 다시 윤곽선 시야 + 소리 노출 활성 상태로 되돌립니다.
    /// </summary>
    public static void NotifyPortalClosed()
    {
        ClearActiveExposures();
        if (!IsPortalOpen)
            return;

        IsPortalOpen = false;
        OnPortalStateChanged?.Invoke(false);
    }

    public static void ResetForNewRound()
    {
        ClearActiveExposures();
        bool changed = IsPortalOpen;
        IsPortalOpen = false;
        if (changed)
            OnPortalStateChanged?.Invoke(false);
    }

    public static void ClearActiveExposures()
    {
        InstantEntries.Clear();
        ContinuousEntries.Clear();
    }

    public static void ResetStateForTests(SoundExposureConfig testConfig = null)
    {
        InstantEntries.Clear();
        ContinuousEntries.Clear();
        IsPortalOpen = false;
        _registeredSeeker = null;
        _config = testConfig;
    }

    public static void ReportSoundAtTime(
        Vector3 position,
        SoundExposureType type,
        float maxHearingDistance,
        Vector3 seekerPosition,
        float currentTime,
        Transform followTarget = null,
        string sourceId = null,
        bool isActive = true,
        SoundSourceCategory category = SoundSourceCategory.Custom,
        float revealRadiusOverride = -1f)
    {
        string resolvedId = ResolveSourceId(sourceId, category);
        Vector3 effectivePosition = followTarget != null ? followTarget.position : position;

        OnSoundReported?.Invoke(new SoundExposureEvent(
            effectivePosition,
            type,
            maxHearingDistance,
            followTarget,
            resolvedId,
            isActive,
            category));

        if (IsPortalOpen)
            return;

        if (type == SoundExposureType.Continuous)
        {
            if (!isActive || maxHearingDistance <= 0f)
            {
                RemoveContinuousEntry(followTarget, resolvedId);
                return;
            }

            UpsertContinuousEntry(new ContinuousEntry
            {
                Position = effectivePosition,
                FollowTarget = followTarget,
                SourceId = resolvedId,
                Category = category,
                MaxHearingDistance = maxHearingDistance,
                RevealRadiusOverride = revealRadiusOverride
            });
            return;
        }

        if (!isActive || maxHearingDistance <= 0f)
            return;

        float distanceToSeeker = Vector3.Distance(seekerPosition, effectivePosition);
        float duration = Config.EvaluateInstantDuration(distanceToSeeker, maxHearingDistance);
        if (duration <= 0f)
            return;

        float expiresAt = currentTime + duration;
        UpsertInstantEntry(new InstantEntry
        {
            Position = effectivePosition,
            FollowTarget = followTarget,
            SourceId = resolvedId,
            Category = category,
            ExpiresAt = expiresAt,
            RevealRadiusOverride = revealRadiusOverride
        });
    }

    /// <summary>
    /// 현재 프레임에서 술래 화면 셰이더에 전달할 3D 컬러 노출 구 목록(xyz=월드 중심, w=반경)과
    /// 현재 노출 중인 도망자 Transform 집합을 수집합니다.
    /// </summary>
    public static void CollectActiveRevealZones(
        Vector3 seekerPosition,
        float currentTime,
        List<Vector4> outZones,
        HashSet<Transform> outExposedTargets)
    {
        outZones.Clear();
        outExposedTargets?.Clear();

        if (IsPortalOpen)
            return;

        SoundExposureConfig cfg = Config;
        float defaultRadius = Mathf.Max(0.1f, cfg.revealRadius);
        float heightOffset = cfg.revealHeightOffset;
        float fadeDuration = Mathf.Max(0f, cfg.expiryFadeDuration);

        // 1. 순간 소리 정리 및 수집
        for (int i = InstantEntries.Count - 1; i >= 0; i--)
        {
            InstantEntry entry = InstantEntries[i];
            if (currentTime >= entry.ExpiresAt)
            {
                InstantEntries.RemoveAt(i);
                continue;
            }

            Vector3 worldPos = entry.FollowTarget != null ? entry.FollowTarget.position : entry.Position;
            entry.Position = worldPos;
            InstantEntries[i] = entry;

            float baseRadius = entry.RevealRadiusOverride > 0f ? entry.RevealRadiusOverride : defaultRadius;
            float remaining = entry.ExpiresAt - currentTime;
            float radius = (fadeDuration > 0f && remaining < fadeDuration)
                ? baseRadius * Mathf.Clamp01(remaining / fadeDuration)
                : baseRadius;

            if (radius <= 0.01f)
                continue;

            Vector3 center = entry.FollowTarget != null ? worldPos + Vector3.up * heightOffset : worldPos;
            AddOrMergeZone(outZones, center, radius);
            if (entry.FollowTarget != null)
                outExposedTargets?.Add(entry.FollowTarget);
        }

        // 2. 지속 소리 거리 판정 및 수집
        for (int i = ContinuousEntries.Count - 1; i >= 0; i--)
        {
            ContinuousEntry entry = ContinuousEntries[i];
            bool hadTarget = !ReferenceEquals(entry.FollowTarget, null);
            if (hadTarget && entry.FollowTarget == null)
            {
                ContinuousEntries.RemoveAt(i);
                continue;
            }

            Vector3 worldPos = entry.FollowTarget != null ? entry.FollowTarget.position : entry.Position;
            entry.Position = worldPos;
            ContinuousEntries[i] = entry;

            float sqrDist = (seekerPosition - worldPos).sqrMagnitude;
            float maxDist = entry.MaxHearingDistance;
            if (sqrDist > maxDist * maxDist)
                continue;

            float radius = entry.RevealRadiusOverride > 0f ? entry.RevealRadiusOverride : defaultRadius;
            Vector3 center = entry.FollowTarget != null ? worldPos + Vector3.up * heightOffset : worldPos;
            AddOrMergeZone(outZones, center, radius);
            if (entry.FollowTarget != null)
                outExposedTargets?.Add(entry.FollowTarget);
        }
    }

    private static void AddOrMergeZone(List<Vector4> outZones, Vector3 center, float radius)
    {
        for (int i = 0; i < outZones.Count; i++)
        {
            Vector4 existing = outZones[i];
            Vector3 existingCenter = new Vector3(existing.x, existing.y, existing.z);
            if ((existingCenter - center).sqrMagnitude <= 0.04f)
            {
                if (radius > existing.w)
                    outZones[i] = new Vector4(center.x, center.y, center.z, radius);
                return;
            }
        }

        if (outZones.Count < MaxShaderRevealZones)
            outZones.Add(new Vector4(center.x, center.y, center.z, radius));
    }

    private static void UpsertInstantEntry(InstantEntry incoming)
    {
        for (int i = 0; i < InstantEntries.Count; i++)
        {
            InstantEntry existing = InstantEntries[i];
            if (existing.FollowTarget == incoming.FollowTarget &&
                string.Equals(existing.SourceId, incoming.SourceId, StringComparison.Ordinal))
            {
                // 같은 대상의 순간 소리는 더 긴 남은 노출 시간을 유지
                if (incoming.ExpiresAt > existing.ExpiresAt)
                    InstantEntries[i] = incoming;
                else
                {
                    existing.Position = incoming.Position;
                    InstantEntries[i] = existing;
                }
                return;
            }
        }

        InstantEntries.Add(incoming);
    }

    private static void UpsertContinuousEntry(ContinuousEntry incoming)
    {
        for (int i = 0; i < ContinuousEntries.Count; i++)
        {
            ContinuousEntry existing = ContinuousEntries[i];
            if (existing.FollowTarget == incoming.FollowTarget &&
                string.Equals(existing.SourceId, incoming.SourceId, StringComparison.Ordinal))
            {
                ContinuousEntries[i] = incoming;
                return;
            }
        }

        ContinuousEntries.Add(incoming);
    }

    private static void RemoveContinuousEntry(Transform followTarget, string sourceId)
    {
        for (int i = ContinuousEntries.Count - 1; i >= 0; i--)
        {
            ContinuousEntry existing = ContinuousEntries[i];
            if (existing.FollowTarget == followTarget &&
                (string.IsNullOrEmpty(sourceId) || string.Equals(existing.SourceId, sourceId, StringComparison.Ordinal)))
            {
                ContinuousEntries.RemoveAt(i);
            }
        }
    }

    private static string ResolveSourceId(string sourceId, SoundSourceCategory category)
    {
        return string.IsNullOrEmpty(sourceId) ? category.ToString() : sourceId;
    }

    private static Vector3 ResolveSeekerPosition()
    {
        if (_registeredSeeker != null)
            return _registeredSeeker.position;

        Camera mainCam = Camera.main;
        if (mainCam != null)
            return mainCam.transform.position;

        return Vector3.zero;
    }
}
