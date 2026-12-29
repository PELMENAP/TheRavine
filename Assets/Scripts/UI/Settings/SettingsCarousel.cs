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
            row.RegisterCallback<GeometryChangedEvent>(e =>
                row.EnableInClassList("menu-row--stack", e.newRect.width < 460));
            return row;
        }

        public static Action<bool> Flag(VisualElement parent, string title, Action<bool> write)
        {
            bool value = false;
            var button = UiKit.Press(Row(parent, title), "", () => write(!value));
            button.AddToClassList("menu-setting");
            string Caption() => value ? Loc.Get("settings.on") + "   ●" : "●   " + Loc.Get("settings.off");
            Loc.Watch(button, () => UiKit.Set(button, Caption()));
            return state =>
            {
                value = state;
                UiKit.Set(button, Caption());
                button.EnableInClassList("button--selected", state);
            };
        }

        public static Action<int> Choice(VisualElement parent, string title, int count, Func<int,string> label, Action<int> write)
        {
            var row = Row(parent, title);
            if (count < 1) return _ => { };
            int index = 0;
            if (count <= 4)
            {
                var group = UiKit.Box(row, "ui-row");
                group.style.flexShrink = 1;
                group.style.maxWidth = Length.Percent(100);
                var buttons = new Button[count];
                void Select(int value)
                {
                    index = Mathf.Clamp(value, 0, count - 1);
                    for (int i = 0; i < count; i++)
                    {
                        UiKit.Set(buttons[i], label(i));
                        buttons[i].EnableInClassList("button--selected", index == i);
                    }
                }
                for (int i = 0; i < count; i++)
                {
                    int item = i;
                    buttons[i] = UiKit.Press(group, "", () => { Select(item); write(item); });
                }
                Loc.Watch(group, () => Select(index));
                return Select;
            }
            // Keep the list in the page scroll view, including on panels with an empty runtime theme.
            var options = UiKit.Box(parent, "menu-options");
            UiKit.Show(options, false);
            var choices = new Button[count];
            bool open = false;
            Button field = null;
            field = UiKit.Press(row, "", () => Expand(!open));
            field.AddToClassList("menu-setting");
            void UpdateField(int value)
            {
                index = Mathf.Clamp(value, 0, count - 1);
                UiKit.Set(field, label(index) + (open ? "  ▲" : "  ▼"));
                for (int i = 0; i < count; i++)
                {
                    UiKit.Set(choices[i], label(i));
                    choices[i].EnableInClassList("button--selected", i == index);
                }
            }
            void Expand(bool expanded)
            {
                open = expanded;
                UiKit.Show(options, open);
                UpdateField(index);
                if (open) options.schedule.Execute(() => { if (open) choices[index].Focus(); });
                else field.Focus();
            }
            for (int i = 0; i < count; i++)
            {
                int item = i;
                choices[i] = UiKit.Press(options, "", () =>
                {
                    bool changed = item != index;
                    index = item;
                    Expand(false);
                    if (changed) write(item);
                });
            }
            options.RegisterCallback<NavigationCancelEvent>(e =>
            {
                e.StopPropagation();
                Expand(false);
            });
            Loc.Watch(field, () => UpdateField(index));
            return UpdateField;
        }
    }
}
