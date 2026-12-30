using Fusion;
using System.Collections.Generic;
using UnityEngine;
using static RoundRules;

public class PortalManager : NetworkBehaviour
{
    public const float SignalInterval = 30f;
    public const float RevealSeconds = 5f;
    public List<GameObject> portals = new();
    [SerializeField] private AudioClip buttonSignal;
    [SerializeField] private Shader buttonShader;

    [Networked, Capacity(ButtonCount)] private NetworkArray<Vector3> Positions => default;
    [Networked] private int PressedMask { get; set; }
    [Networked] private int OpenPortal { get; set; } // 0 = 닫힘, 나머지는 인덱스 + 1
    [Networked] private TickTimer SignalTimer { get; set; }
    [Networked] public TickTimer EscapeTimer { get; private set; }

    public bool IsOpen => OpenPortal != 0;
    public bool HasTimedOut => EscapeTimer.Expired(Runner);
    public bool AllButtonsPressed => AllPressed(PressedMask);
    public bool ButtonsActive => SignalTimer.IsRunning;
    public bool Revealing => ButtonsActive && (SignalTimer.RemainingTime(Runner) ?? 0f) > SignalInterval - RevealSeconds && SignalNumber > 0;
    [Networked] private int SignalNumber { get; set; }

    private readonly Transform[] buttons = new Transform[ButtonCount];
    private readonly AudioSource[] speakers = new AudioSource[ButtonCount];
    private Material postMaterial, capMaterial;
    private int lastSignal;

    public Vector3 ButtonPosition(int index) => Positions[index];
    public bool IsPressed(int index) => (PressedMask & (1 << index)) != 0;
    public Vector3 PortalPosition => portals[OpenPortal - 1].transform.position;

    public void BeginRound()
    {
        if (!Object.HasStateAuthority) return;
        EndRound();
        Physics.SyncTransforms();
        var scene = gameObject.scene.GetPhysicsScene();
        for (int i = 0; i < ButtonCount; i++)
            Positions.Set(i, FindGround(scene, i));
        SignalTimer = TickTimer.CreateFromSeconds(Runner, SignalInterval);
    }

    // PrototypeRoundScene의 외벽 안쪽에서 사분면마다 한 곳씩 선택한다.
    private static Vector3 FindGround(PhysicsScene scene, int quadrant)
    {
        float xSign = (quadrant & 1) == 0 ? -1 : 1;
        float zSign = (quadrant & 2) == 0 ? -1 : 1;
        for (int attempt = 0; attempt < 128; attempt++)
        {
            var origin = new Vector3(xSign * Random.Range(2.5f, 16f), 18f, zSign * Random.Range(2.5f, 16f));
            if (!scene.Raycast(origin, Vector3.down, out var hit, 18.1f, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore) || hit.normal.y < 0.9f ||
                hit.point.y < 0.65f || hit.collider.GetComponentInParent<PlayerGameState>() != null)
                continue;
            if (!scene.SphereCast(hit.point + Vector3.up * 0.55f, 0.45f, Vector3.up, out _, 1.3f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return hit.point;
        }
        // 맵에 적합한 지형이 없는 경우 기존 플레이어 시작 지점을 사용한다.
        return PrototypeSpawnLayout.Get(quadrant);
    }

    public int NearbyButton(Vector3 position)
    {
        if (!ButtonsActive) return 0;
        for (int i = 0; i < ButtonCount; i++)
            if (!IsPressed(i) && (position - Positions[i]).sqrMagnitude <= 2.5f * 2.5f)
                return i + 1;
        return 0;
    }

    public void ActivateButton(int number)
    {
        if (!Object.HasStateAuthority || !ButtonsActive) return;
        PressedMask = Press(PressedMask, number);
    }

    public bool TryOpen()
    {
        if (!Object.HasStateAuthority || IsOpen || !ButtonsActive) return false;
        int choice = 0;
        int count = 0;
        for (int i = 0; i < portals.Count; i++)
        {
            if (portals[i] == null) continue;
            count++;
            if (Random.Range(0, count) == 0) choice = i + 1;
        }
        if (choice == 0) return false;
        OpenPortal = choice;
        SignalTimer = TickTimer.None;
        EscapeTimer = TickTimer.CreateFromSeconds(Runner, EscapeSeconds);
        RefreshWorld();
        return true;
    }

    public void EndRound()
    {
        if (!Object.HasStateAuthority) return;
        OpenPortal = PressedMask = SignalNumber = 0;
        EscapeTimer = SignalTimer = TickTimer.None;
        RefreshWorld();
    }

    public override void FixedUpdateNetwork()
    {
        if (!Object.HasStateAuthority || !SignalTimer.Expired(Runner)) return;
        SignalNumber++;
        SignalTimer = TickTimer.CreateFromSeconds(Runner, SignalInterval);
    }

    public override void Render() => RefreshWorld();

    private void RefreshWorld()
    {
        for (int i = 0; i < portals.Count; i++)
        {
            bool visible = OpenPortal == i + 1;
            if (portals[i] != null && portals[i].activeSelf != visible)
                portals[i].SetActive(visible);
        }

        for (int i = 0; i < ButtonCount; i++)
        {
            bool visible = ButtonsActive && !IsPressed(i);
            if (buttons[i] == null && visible) CreateButton(i);
            if (buttons[i] == null) continue;
            if (buttons[i].gameObject.activeSelf != visible) buttons[i].gameObject.SetActive(visible);
            if (!visible) continue;
            buttons[i].position = Positions[i];
            if (lastSignal != SignalNumber && Revealing && buttonSignal != null)
                speakers[i].PlayOneShot(buttonSignal);
        }
        lastSignal = SignalNumber;
    }

    private void CreateButton(int index)
    {
        if (postMaterial == null)
        {
            postMaterial = new Material(buttonShader) { color = new Color(0.09f, 0.13f, 0.16f) };
            capMaterial = new Material(buttonShader) { color = new Color(1f, 0.55f, 0.04f) };
            capMaterial.EnableKeyword("_EMISSION");
            capMaterial.SetColor("_EmissionColor", new Color(1f, 0.35f, 0.03f) * 2f);
        }
        Transform root = new GameObject($"Escape Button {index + 1}").transform;
        root.SetParent(transform, false);
        buttons[index] = root;
        CreatePart(root, postMaterial, 0.45f, new Vector3(0.35f, 0.45f, 0.35f));
        CreatePart(root, capMaterial, 1f, new Vector3(0.7f, 0.1f, 0.7f));
        var source = root.gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0.85f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.maxDistance = 60f;
        source.volume = 0.4f;
        speakers[index] = source;
    }

    private static void CreatePart(Transform root, Material material, float height, Vector3 scale)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        part.GetComponent<Collider>().enabled = false;
        part.transform.SetParent(root, false);
        part.transform.localPosition = Vector3.up * height;
        part.transform.localScale = scale;
        part.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    private void OnDestroy()
    {
        if (postMaterial != null) Destroy(postMaterial);
        if (capMaterial != null) Destroy(capMaterial);
    }
}
