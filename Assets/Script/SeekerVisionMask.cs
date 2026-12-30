using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// 기존 HUD보다 뒤에서 게임 화면만 가린다. 소리나 카메라는 끄지 않는다.
public class SeekerVisionMask : MonoBehaviour
{
    private static readonly int RevealZoneCountId = Shader.PropertyToID("_RevealZoneCount");
    private static readonly int RevealZonesId = Shader.PropertyToID("_RevealZones");
    private static readonly int RevealFeatherId = Shader.PropertyToID("_RevealFeather");

    [Header("Outline Mask")]
    [SerializeField] private Material maskMaterial;

    [Header("Open Eyes Slit (기존 Q키 기능)")]
    [Tooltip("기존 Q키 눈 뜨기(슬릿) 기능 사용 여부 (기본값: 꺼짐)")]
    [SerializeField] private bool enableOpenEyesSlit = false;
    [SerializeField, Range(0.01f, 0.2f)] private float slitHeight = 0.06f;
    [SerializeField, Range(0.1f, 1f)] private float slitWidth = 0.5f;

    [Header("Sound Exposure & Vision Switch")]
    [SerializeField] private SoundExposureConfig soundExposureConfig;
    [Tooltip("디버그/테스트용: 포탈 신호와 무관하게 강제로 일반 시야로 전환")]
    [SerializeField] private bool forceNormalVision = false;

    private PlayerGameState state;
    private PlayerCondition condition;
    private Un movement;
    private Canvas maskCanvas;
    private Material runtimeMaterial;
    private RectTransform top;
    private RectTransform bottom;
    private RectTransform left;
    private RectTransform right;

    private readonly List<Vector4> activeRevealZones = new(SoundExposureSystem.MaxShaderRevealZones);
    private readonly Vector4[] shaderRevealZones = new Vector4[SoundExposureSystem.MaxShaderRevealZones];
    private readonly HashSet<Transform> exposedRunnerTargets = new();
    private readonly HashSet<PlayerGameState> hiddenRunners = new();

    public bool EnableOpenEyesSlit => enableOpenEyesSlit;
    public bool IsNormalVisionActive => forceNormalVision || SoundExposureSystem.IsPortalOpen;

    public void SetForceNormalVision(bool enabled)
    {
        forceNormalVision = enabled;
    }

    private void Awake()
    {
        state = GetComponent<PlayerGameState>();
        condition = GetComponent<PlayerCondition>();
        movement = GetComponent<Un>();
    }

    private void LateUpdate()
    {
        bool isLocalSeeker = state != null && state.Object != null && state.Object.IsValid &&
            state.Object.HasInputAuthority && state.IsSeeker && state.IsInPlayground;

        if (!isLocalSeeker)
        {
            if (maskCanvas != null) maskCanvas.enabled = false;
            RestoreHiddenRunners();
            SoundExposureSystem.UnregisterSeeker(transform);
            return;
        }

        if (soundExposureConfig != null)
            SoundExposureSystem.SetConfigOverride(soundExposureConfig);

        SoundExposureSystem.RegisterSeeker(transform);

        // 포탈이 열리면 즉시 일반 시야(전부 컬러 + 모든 도망자 표시)로 전환하고 소리 노출을 끈다.
        if (IsNormalVisionActive)
        {
            if (maskCanvas != null) maskCanvas.enabled = false;
            RestoreHiddenRunners();
            ClearShaderRevealZones();
            return;
        }

        EnsureMaskCanvas();

        Camera targetCamera = Camera.main;
        if (targetCamera != null)
        {
            if (maskCanvas.worldCamera != targetCamera)
                maskCanvas.worldCamera = targetCamera;
            maskCanvas.planeDistance = Mathf.Max(targetCamera.nearClipPlane + 0.1f, 0.5f);
        }

        maskCanvas.enabled = true;

        bool openSlit = enableOpenEyesSlit &&
            movement != null && movement.OpenEyesHeld && state.CanMove &&
            condition != null && condition.EyesOpen && condition.CurrentStamina > 0f;

        float halfHeight = openSlit ? slitHeight * 0.5f : 0f;
        float halfWidth = openSlit ? slitWidth * 0.5f : 0f;
        SetRect(top, new Vector2(0f, 0.5f + halfHeight), Vector2.one);
        SetRect(bottom, Vector2.zero, new Vector2(1f, 0.5f - halfHeight));
        SetRect(left, new Vector2(0f, 0.5f - halfHeight), new Vector2(0.5f - halfWidth, 0.5f + halfHeight));
        SetRect(right, new Vector2(0.5f + halfWidth, 0.5f - halfHeight), new Vector2(1f, 0.5f + halfHeight));

        SoundExposureSystem.CollectActiveRevealZones(
            transform.position,
            Time.time,
            activeRevealZones,
            exposedRunnerTargets);

        UpdateShaderRevealZones();
        UpdateRunnerVisibilityForOutlineVision(openSlit);
    }

    private void EnsureMaskCanvas()
    {
        if (maskCanvas != null)
            return;

        GameObject canvasObject = new GameObject("Seeker vision mask", typeof(Canvas));
        maskCanvas = canvasObject.GetComponent<Canvas>();
        maskCanvas.renderMode = RenderMode.ScreenSpaceCamera;
        maskCanvas.sortingOrder = -32768;
        top = CreatePanel("Top");
        bottom = CreatePanel("Bottom");
        left = CreatePanel("Left");
        right = CreatePanel("Right");
    }

    private Material GetPanelMaterial()
    {
        if (runtimeMaterial != null)
            return runtimeMaterial;

        if (maskMaterial != null)
        {
            runtimeMaterial = new Material(maskMaterial);
            return runtimeMaterial;
        }

        Shader shader = Shader.Find("Dotori/DepthNormalOutlineHUD");
        if (shader != null)
            runtimeMaterial = new Material(shader);

        return runtimeMaterial;
    }

    private void UpdateShaderRevealZones()
    {
        Material panelMaterial = GetPanelMaterial();
        if (panelMaterial == null)
            return;

        int count = Mathf.Min(activeRevealZones.Count, SoundExposureSystem.MaxShaderRevealZones);
        for (int i = 0; i < count; i++)
            shaderRevealZones[i] = activeRevealZones[i];

        for (int i = count; i < shaderRevealZones.Length; i++)
            shaderRevealZones[i] = Vector4.zero;

        SoundExposureConfig cfg = soundExposureConfig != null ? soundExposureConfig : SoundExposureSystem.Config;
        panelMaterial.SetInt(RevealZoneCountId, count);
        panelMaterial.SetVectorArray(RevealZonesId, shaderRevealZones);
        panelMaterial.SetFloat(RevealFeatherId, Mathf.Max(0f, cfg.revealFeather));
    }

    private void ClearShaderRevealZones()
    {
        if (runtimeMaterial == null)
            return;

        runtimeMaterial.SetInt(RevealZoneCountId, 0);
    }

    private void UpdateRunnerVisibilityForOutlineVision(bool openSlit)
    {
        PlayerGameState[] players = FindObjectsByType<PlayerGameState>(FindObjectsSortMode.None);
        for (int i = 0; i < players.Length; i++)
        {
            PlayerGameState other = players[i];
            if (other == null || other == state || other.IsSeeker)
                continue;

            if (!other.IsInPlayground)
            {
                hiddenRunners.Remove(other);
                continue;
            }

            bool shouldShow = openSlit || exposedRunnerTargets.Contains(other.transform);
            if (shouldShow)
            {
                if (hiddenRunners.Remove(other))
                    SetRemoteRunnerVisuals(other, true);
            }
            else
            {
                hiddenRunners.Add(other);
                SetRemoteRunnerVisuals(other, false);
            }
        }
    }

    private void RestoreHiddenRunners()
    {
        if (hiddenRunners.Count == 0)
            return;

        foreach (PlayerGameState runner in hiddenRunners)
        {
            if (runner != null && runner.IsInPlayground)
                SetRemoteRunnerVisuals(runner, true);
        }

        hiddenRunners.Clear();
    }

    private static void SetRemoteRunnerVisuals(PlayerGameState runner, bool visible)
    {
        if (runner == null || (runner.Object != null && runner.Object.IsValid && runner.Object.HasInputAuthority))
            return;

        foreach (Renderer renderer in runner.GetComponentsInChildren<Renderer>(true))
            renderer.enabled = visible;

        foreach (Canvas canvas in runner.GetComponentsInChildren<Canvas>(true))
            canvas.enabled = visible;
    }

    private RectTransform CreatePanel(string panelName)
    {
        GameObject panel = new GameObject(panelName, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(maskCanvas.transform, false);
        Image image = panel.GetComponent<Image>();
        Material panelMaterial = GetPanelMaterial();
        image.material = panelMaterial;
        image.color = panelMaterial != null ? Color.white : Color.black;
        image.raycastTarget = false;
        return panel.GetComponent<RectTransform>();
    }

    private void SetRect(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private void OnDisable()
    {
        if (maskCanvas != null) maskCanvas.enabled = false;
        RestoreHiddenRunners();
        SoundExposureSystem.UnregisterSeeker(transform);
    }

    private void OnDestroy()
    {
        RestoreHiddenRunners();
        SoundExposureSystem.UnregisterSeeker(transform);
        if (maskCanvas != null) Destroy(maskCanvas.gameObject);
        if (runtimeMaterial != null) Destroy(runtimeMaterial);
    }
}
