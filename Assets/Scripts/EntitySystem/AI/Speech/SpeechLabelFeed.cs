using System.Text;
using TMPro;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ViewControl;

public sealed class SpeechLabelFeed : MonoBehaviour
{
    private const int MeaningKeyBits = 10;
    private const int MeaningKeyShift = 18;

    [SerializeField] private SpeechLexicon lexicon;
    [SerializeField] private TMP_FontAsset font;
    [SerializeField, Min(1)] private int slots = 12;
    [SerializeField, Min(0.1f)] private float showSeconds = 3f;
    [SerializeField, Min(1f)] private float visibleRadius = 40f;
    [SerializeField, Min(4)] private int maxChars = 48;
    [SerializeField] private float labelHeight = 2.5f;
    [SerializeField, Min(0.1f)] private float fontSize = 4f;
    [SerializeField] private Color ink = new Color(0.639f, 0.627f, 0.58f, 1f);

    private struct Slot
    {
        public TextMeshPro Label;
        public double ExpireAt;
        public long Key;
        public int Speaker;
        public bool Live;
    }

    private readonly StringBuilder _text = new(64);
    private Slot[] _slots;
    private int _live;
    private SpeechBus _bus;
    private MapGenerator _map;
    private Camera _camera;
    private bool _attached;

    public void Bind(SpeechBus bus)
    {
        Detach();
        _bus = bus;
        Attach();
    }

    private void Attach()
    {
        if (_bus == null || _attached || !isActiveAndEnabled) return;
        _bus.RetainAudible();
        _attached = true;
    }

    private void Detach()
    {
        if (!_attached) return;
        _bus.ReleaseAudible();
        _attached = false;
    }

    private void Awake() => BuildSlots();

    private void OnEnable()
    {
        if (_bus == null) ServiceLocator.Services.TryGet(out _bus);
        Attach();
    }

    private void OnDisable()
    {
        Detach();
        HideAll();
    }

    private void BuildSlots()
    {
        _slots = new Slot[math.max(slots, 1)];
        var size = new Vector2(maxChars * fontSize * 0.6f, fontSize * 1.4f);
        for (int i = 0; i < _slots.Length; i++)
        {
            var go = new GameObject("SpeechLabel");
            go.transform.SetParent(transform, false);
            go.SetActive(false);

            var label = go.AddComponent<TextMeshPro>();
            if (font != null) label.font = font;
            label.richText = false;
            label.parseCtrlCharacters = false;
            label.fontSize = fontSize;
            label.color = ink;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Truncate;
            label.rectTransform.sizeDelta = size;
            ViewOrientedTransform.Attach(go, ViewOrientMode.Full);

            _slots[i] = new Slot { Label = label, Key = -1L, Speaker = Utterance.External };
        }
    }

    private void HideAll()
    {
        if (_slots == null) return;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Live) continue;
            _slots[i].Live = false;
            _slots[i].Label.gameObject.SetActive(false);
        }
        _live = 0;
    }

    private void Expire()
    {
        double now = SimulationClock.TimeD;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Live || now < _slots[i].ExpireAt) continue;
            _slots[i].Live = false;
            _slots[i].Label.gameObject.SetActive(false);
            _live--;
        }
    }

    private void LateUpdate()
    {
        if (_bus == null)
        {
            if (ServiceLocator.Services.TryGet(out _bus)) Attach();
            return;
        }

        if (_live > 0) Expire();

        var audible = _bus.Audible;
        if (!audible.IsCreated) return;
        int n = audible.Length;
        if (n == 0) return;

        var lex = lexicon != null ? lexicon : SpeechLexicon.Default;
        ref readonly var r = ref SimulationRules.Frame;
        bool canShow = TryResolveView();
        for (int i = 0; i < n; i++)
        {
            var u = audible[i];
            float radius = r.SpeechRadius * math.lerp(r.SpeechMinRadiusFraction, 1f, u.Loudness * (1f / 255f));
            DialogSystem.Instance.Publish(new Vector3(u.Pos.x, 0f, u.Pos.y), radius, lex.Label(u.Tokens, u.Len));
            if (canShow) Show(in u, lex);
        }
    }

    private bool TryResolveView()
    {
        if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
        if (_map == null) ServiceLocator.Services.TryGet(out _map);
        return _camera != null && _map != null;
    }

    private void Show(in Utterance u, SpeechLexicon lex)
    {
        int len = math.min((int)u.Len, SimulationRules.SpeechLen);
        if (len <= 0) return;

        Vector3 eye = _camera.transform.position;
        float dx = u.Pos.x - eye.x;
        float dz = u.Pos.y - eye.z;
        if (dx * dx + dz * dz > visibleRadius * visibleRadius) return;

        var at = new Vector3(u.Pos.x, _map.SampleHeightBilinear(u.Pos.x, u.Pos.y) + labelHeight, u.Pos.y);
        Vector3 view = _camera.WorldToViewportPoint(at);
        if (view.z <= 0f || view.x < -0.1f || view.x > 1.1f || view.y < -0.1f || view.y > 1.1f) return;

        int colony = _bus.ColonyOf(u.Speaker);
        long key = StateKey(colony, in u, len);
        int index = Acquire(u.Speaker);
        ref Slot slot = ref _slots[index];

        if (!slot.Live)
        {
            slot.Live = true;
            _live++;
            slot.Label.gameObject.SetActive(true);
        }
        slot.Speaker = u.Speaker;
        slot.ExpireAt = SimulationClock.TimeD + showSeconds;
        slot.Label.transform.position = at;

        if (slot.Key == key) return;
        slot.Key = key;
        lex.AppendWorldLabel(_text, colony, u.Tokens, len, maxChars);
        slot.Label.SetText(_text);
    }

    private static long StateKey(int colony, in Utterance u, int len)
    {
        uint tokenMask = (1u << (len * SimulationRules.SpeechTokenBits)) - 1u;
        long key = (u.Tokens & tokenMask) | ((long)len << 16);
        for (int s = 0; s < len; s++)
            key |= (long)SpeechMetrics.Meaning(colony, u.Token(s)) << (MeaningKeyShift + s * MeaningKeyBits);
        return key;
    }

    private int Acquire(int speaker)
    {
        int free = -1;
        int oldest = 0;
        double oldestAt = double.MaxValue;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Live)
            {
                if (free < 0) free = i;
                continue;
            }
            if (speaker >= 0 && _slots[i].Speaker == speaker) return i;
            if (_slots[i].ExpireAt >= oldestAt) continue;
            oldestAt = _slots[i].ExpireAt;
            oldest = i;
        }
        return free >= 0 ? free : oldest;
    }
}
