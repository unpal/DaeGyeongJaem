using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class SoundExposureSystemTests
{
    private SoundExposureConfig testConfig;
    private readonly List<GameObject> spawnedObjects = new();
    private readonly List<Vector4> zones = new();
    private readonly HashSet<Transform> exposedTargets = new();

    [SetUp]
    public void SetUp()
    {
        testConfig = ScriptableObject.CreateInstance<SoundExposureConfig>();
        testConfig.expiryFadeDuration = 0f;
        SoundExposureSystem.ResetStateForTests(testConfig);
    }

    [TearDown]
    public void TearDown()
    {
        SoundExposureSystem.ResetStateForTests(null);
        if (testConfig != null)
            Object.DestroyImmediate(testConfig);

        foreach (GameObject go in spawnedObjects)
        {
            if (go != null)
                Object.DestroyImmediate(go);
        }
        spawnedObjects.Clear();
    }

    private Transform CreateRunner(Vector3 position)
    {
        var go = new GameObject("TestRunner");
        go.transform.position = position;
        spawnedObjects.Add(go);
        return go.transform;
    }

    [Test]
    public void InstantSound_DistanceBands_ReturnExpectedDurations()
    {
        Assert.That(testConfig.EvaluateInstantDuration(0f, 30f), Is.EqualTo(5f).Within(0.001f));
        Assert.That(testConfig.EvaluateInstantDuration(10f, 30f), Is.EqualTo(5f).Within(0.001f));
        Assert.That(testConfig.EvaluateInstantDuration(15f, 30f), Is.EqualTo(3f).Within(0.001f));
        Assert.That(testConfig.EvaluateInstantDuration(20f, 30f), Is.EqualTo(3f).Within(0.001f));
        Assert.That(testConfig.EvaluateInstantDuration(25f, 30f), Is.EqualTo(1f).Within(0.001f));
        Assert.That(testConfig.EvaluateInstantDuration(30f, 30f), Is.EqualTo(1f).Within(0.001f));
        Assert.That(testConfig.EvaluateInstantDuration(30.1f, 30f), Is.EqualTo(0f).Within(0.001f));
        Assert.That(testConfig.EvaluateInstantDuration(18f, 15f), Is.EqualTo(0f).Within(0.001f));
    }

    [Test]
    public void InstantSound_FollowsMovingRunnerAndExpiresOnTime()
    {
        Transform runner = CreateRunner(new Vector3(0f, 0f, 15f));
        Vector3 seekerPos = Vector3.zero;

        SoundExposureSystem.ReportSoundAtTime(
            runner.position,
            SoundExposureType.Instant,
            30f,
            seekerPos,
            currentTime: 100f,
            followTarget: runner,
            sourceId: "Fall",
            isActive: true,
            category: SoundSourceCategory.Fall);

        runner.position = new Vector3(4f, 0f, 18f);
        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 102.5f, zones, exposedTargets);

        Assert.That(zones.Count, Is.EqualTo(1));
        Assert.That(zones[0].x, Is.EqualTo(4f).Within(0.01f));
        Assert.That(zones[0].y, Is.EqualTo(testConfig.revealHeightOffset).Within(0.01f));
        Assert.That(zones[0].z, Is.EqualTo(18f).Within(0.01f));
        Assert.That(exposedTargets.Contains(runner), Is.True);

        // 10~20m 구간 = 3초 -> 103.0초에 만료
        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 103.05f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(0));
        Assert.That(exposedTargets.Count, Is.EqualTo(0));
    }

    [Test]
    public void ContinuousSound_RespectsMaxDistanceAndStopsImmediately()
    {
        Transform runner = CreateRunner(new Vector3(0f, 0f, 8f));
        Vector3 seekerPos = Vector3.zero;

        SoundExposureSystem.ReportSoundAtTime(
            runner.position,
            SoundExposureType.Continuous,
            10f,
            seekerPos,
            currentTime: 10f,
            followTarget: runner,
            sourceId: "Walk",
            isActive: true,
            category: SoundSourceCategory.Walk);

        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 10.5f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(1));
        Assert.That(exposedTargets.Contains(runner), Is.True);

        // 10m 밖으로 이동하면 노출되지 않음
        runner.position = new Vector3(0f, 0f, 12f);
        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 11f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(0));
        Assert.That(exposedTargets.Count, Is.EqualTo(0));

        // 다시 10m 안으로 들어오면 재노출
        runner.position = new Vector3(0f, 0f, 9f);
        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 11.5f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(1));

        // 행동 종료 시 즉시 노출 종료
        SoundExposureSystem.ReportSoundAtTime(
            runner.position,
            SoundExposureType.Continuous,
            10f,
            seekerPos,
            currentTime: 12f,
            followTarget: runner,
            sourceId: "Walk",
            isActive: false,
            category: SoundSourceCategory.Walk);

        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 12.1f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(0));
    }

    [Test]
    public void ContinuousSound_IndependentSourcesDoNotCancelEachOther()
    {
        Transform runner = CreateRunner(new Vector3(0f, 0f, 5f));
        Vector3 seekerPos = Vector3.zero;

        SoundExposureSystem.ReportSoundAtTime(runner.position, SoundExposureType.Continuous, 10f, seekerPos, 1f, runner, "Walk", true, SoundSourceCategory.Walk);
        SoundExposureSystem.ReportSoundAtTime(runner.position, SoundExposureType.Continuous, 20f, seekerPos, 1f, runner, "Button", true, SoundSourceCategory.Button);
        SoundExposureSystem.ReportSoundAtTime(runner.position, SoundExposureType.Continuous, 10f, seekerPos, 2f, runner, "Walk", false, SoundSourceCategory.Walk);

        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 2.5f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(1));
        Assert.That(exposedTargets.Contains(runner), Is.True);
    }

    [Test]
    public void PortalOpened_DisablesExposureAndClearsExistingZones()
    {
        Transform runner = CreateRunner(new Vector3(0f, 0f, 5f));
        Vector3 seekerPos = Vector3.zero;

        SoundExposureSystem.ReportSoundAtTime(runner.position, SoundExposureType.Instant, 30f, seekerPos, 10f, runner, "Fall", true, SoundSourceCategory.Fall);
        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 10.5f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(1));

        SoundExposureSystem.NotifyPortalOpened();
        Assert.That(SoundExposureSystem.IsPortalOpen, Is.True);

        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 10.6f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(0));

        // 포탈 열림 중에는 새 소리도 노출되지 않음
        SoundExposureSystem.ReportSoundAtTime(runner.position, SoundExposureType.Continuous, 20f, seekerPos, 11f, runner, "Run", true, SoundSourceCategory.Run);
        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 11.1f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(0));

        // 새 라운드 초기화 후 다시 정상 동작
        SoundExposureSystem.ResetForNewRound();
        Assert.That(SoundExposureSystem.IsPortalOpen, Is.False);
        SoundExposureSystem.ReportSoundAtTime(runner.position, SoundExposureType.Continuous, 20f, seekerPos, 12f, runner, "Run", true, SoundSourceCategory.Run);
        SoundExposureSystem.CollectActiveRevealZones(seekerPos, 12.1f, zones, exposedTargets);
        Assert.That(zones.Count, Is.EqualTo(1));
    }

    [Test]
    public void ClimbingConfig_DefaultCrouchSpeedIsHalfWalkSpeed()
    {
        ClimbingConfig cfg = ScriptableObject.CreateInstance<ClimbingConfig>();
        try
        {
            Assert.That(cfg.crouchSpeedMultiplier, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(cfg.walkSpeed * cfg.crouchSpeedMultiplier, Is.EqualTo(cfg.walkSpeed * 0.5f).Within(0.001f));
        }
        finally
        {
            Object.DestroyImmediate(cfg);
        }
    }
}
