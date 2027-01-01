using UnityEngine;
using UnityEngine.UIElements;

// The retained field gets focus on open and after submit. Other fields may take it.
public sealed class AlwaysFocusedInput : MonoBehaviour
{
    public static void Bind(TextField field, EventCallback<KeyDownEvent> edit)
    {
        field.RegisterCallback(edit, TrickleDown.TrickleDown);
    }

    public static void Focus(TextField field)
    {
        field.schedule.Execute(() =>
        {
            if (field.panel != null && field.worldBound.width > 0) field.Focus();
        });
    }
}
