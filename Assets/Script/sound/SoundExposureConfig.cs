using System;
using UnityEngine;

[CreateAssetMenu(fileName = "SoundExposureConfig", menuName = "DaeGyeongJaem/Sound Exposure Config")]
public class SoundExposureConfig : ScriptableObject
{
    [Serializable]
    public struct InstantDistanceBand
    {
        [Tooltip("술래와의 최대 거리 (m, 이하 구간 적용)")]
        [Min(0f)] public float maxDistance;
        [Tooltip("해당 구간에서 술래에게 노출되는 시간 (초)")]
        [Min(0f)] public float exposureDuration;
    }

    [Header("Instant Sound Distance Table (순간 소리 거리 구간표)")]
    [Tooltip("거리 오름차순으로 정렬해 평가합니다. 모든 구간을 초과하면 노출되지 않습니다.")]
    public InstantDistanceBand[] instantDistanceBands =
    {
        new InstantDistanceBand { maxDistance = 10f, exposureDuration = 5f },
        new InstantDistanceBand { maxDistance = 20f, exposureDuration = 3f },
        new InstantDistanceBand { maxDistance = 30f, exposureDuration = 1f }
    };

    [Header("T1 Sound Max Hearing Distances (m)")]
    [Tooltip("낙하 (순간 소리) 최대 들리는 거리")]
    [Min(0f)] public float fallMaxDistance = 30f;
    [Tooltip("달리기 (지속 소리) 최대 들리는 거리")]
    [Min(0f)] public float runMaxDistance = 20f;
    [Tooltip("소생 (지속 소리, 10초) 최대 들리는 거리")]
    [Min(0f)] public float reviveMaxDistance = 20f;
    [Tooltip("버튼 누르기 (지속 소리, 최대 7초) 최대 들리는 거리")]
    [Min(0f)] public float buttonMaxDistance = 20f;
    [Tooltip("걷기 (지속 소리) 최대 들리는 거리")]
    [Min(0f)] public float walkMaxDistance = 10f;
    [Tooltip("등반 (지속 소리) 최대 들리는 거리")]
    [Min(0f)] public float climbMaxDistance = 10f;

    [Header("Trigger Conditions")]
    [Tooltip("착지 시 낙하 소리(순간 소리)를 발생시키는 최소 낙하 높이 (m)")]
    [Min(0f)] public float fallSoundMinHeight = 1.0f;
    [Tooltip("true면 벽에 매달려 이동/도약할 때만 등반 소리 발생, false면 매달린 내내 발생")]
    public bool climbSoundRequiresMovement = true;

    [Header("Color Reveal Sphere (3D 구 영역)")]
    [Tooltip("소리 난 위치를 중심으로 실제 컬러가 보이는 3D 구 반경 (m)")]
    [Min(0.1f)] public float revealRadius = 2.6f;
    [Tooltip("컬러 구 경계의 부드러운 페더링 너비 (m)")]
    [Min(0f)] public float revealFeather = 0.8f;
    [Tooltip("도망자 발 위치 기준 컬러 구 중심 Y 오프셋 (m)")]
    public float revealHeightOffset = 0.9f;
    [Tooltip("순간 소리 노출 만료 직전 페이드아웃 시간 (초, 0이면 즉시 종료)")]
    [Min(0f)] public float expiryFadeDuration = 0.25f;

    [Header("Temporary Audio Intervals (초)")]
    [Min(0.05f)] public float walkAudioInterval = 0.55f;
    [Min(0.05f)] public float runAudioInterval = 0.35f;
    [Min(0.05f)] public float climbAudioInterval = 0.5f;

    public float EvaluateInstantDuration(float distanceToSeeker, float maxHearingDistance)
    {
        if (maxHearingDistance <= 0f || distanceToSeeker < 0f || distanceToSeeker > maxHearingDistance)
            return 0f;

        if (instantDistanceBands == null || instantDistanceBands.Length == 0)
            return 0f;

        float bestMaxDist = float.MaxValue;
        float selectedDuration = 0f;
        bool matched = false;

        for (int i = 0; i < instantDistanceBands.Length; i++)
        {
            InstantDistanceBand band = instantDistanceBands[i];
            if (distanceToSeeker <= band.maxDistance && band.maxDistance < bestMaxDist)
            {
                bestMaxDist = band.maxDistance;
                selectedDuration = Mathf.Max(0f, band.exposureDuration);
                matched = true;
            }
        }

        return matched ? selectedDuration : 0f;
    }
}
