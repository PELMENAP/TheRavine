using UnityEngine;
using UnityEngine.UIElements;

public class ButtonAudioController : MonoBehaviour
{
    [SerializeField] private UISoundType soundType = UISoundType.Click;
    private Button button;

    public void Bind(Button target)
    {
        OnDisable();
        button = target;
        if (button != null) button.clicked += OnClickAudio;
    }

    private void OnClickAudio() => UISoundSystem.Instance?.Play(soundType);

    private void OnDisable()
    {
        if (button != null) button.clicked -= OnClickAudio;
        button = null;
    }
}
