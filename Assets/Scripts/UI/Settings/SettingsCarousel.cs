using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Base
{
    public sealed class SettingsCarousel : MonoBehaviour
    {
        private VisualElement[] pages;
        private Label caption;
        private string[] titles;
        private int current;

        public VisualElement[] Build(VisualElement parent, params string[] names)
        {
            titles = names;
            var row = UiKit.Box(parent, "menu-row");
            UiKit.Press(row, "<", Previous);
            caption = UiKit.Text(row, "");
            UiKit.Press(row, ">", Next);
            pages = new VisualElement[names.Length];
            for (int i = 0; i < names.Length; i++) pages[i] = UiKit.Scroll(parent);
            Loc.Watch(caption, () => Move(0));
            return pages;
        }

        public void Next() => Move(1);
        public void Previous() => Move(-1);

        private void Move(int direction)
        {
            current = (current + direction + pages.Length) % pages.Length;
            UiKit.Set(caption, Loc.Get(titles[current]));
            for (int i = 0; i < pages.Length; i++) UiKit.Show(pages[i], i == current);
        }

        public static VisualElement Row(VisualElement parent, string title)
        {
            var row = UiKit.Box(parent, "menu-row");
            UiStyle.Reading(UiKit.TextKey(row, title));
            return row;
        }

        public static Action<bool> Flag(VisualElement parent, string title, Action<bool> write)
        {
            bool value = false;
            var button = UiKit.Press(Row(parent, title), "", () => write(!value));
            button.AddToClassList("menu-setting");
            Loc.Watch(button, () => UiKit.Set(button, Loc.Get(value ? "settings.on" : "settings.off")));
            return state =>
            {
                value = state;
                UiKit.Set(button, state ? Loc.Get("settings.on") : Loc.Get("settings.off"));
                button.EnableInClassList("button--selected", state);
            };
        }

        public static Action<int> Choice(VisualElement parent, string title, int count, Func<int,string> label, Action<int> write)
        {
            var row = Row(parent, title);
            int index = 0;
            UiKit.Press(row, "<", () => write((index + count - 1) % count));
            var text = UiKit.Text(row, "", "menu-value");
            UiKit.Press(row, ">", () => write((index + 1) % count));
            Loc.Watch(text, () => UiKit.Set(text, label(index)));
            return value =>
            {
                index = Mathf.Clamp(value, 0, count - 1);
                UiKit.Set(text, label(index));
            };
        }
    }
}
