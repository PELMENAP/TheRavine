using System;
using LitMotion;
using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Generator;

namespace TheRavine.Inventory
{
    public sealed class WorldEditFeedback : IDisposable
    {
        private const int MarkerCount = 4;
        private const int FlyerCount = 6;
        private const float MarkerDuration = 0.7f;
        private const float FlightDuration = 0.45f;
        private const float FlightArc = 60f;

        public const string PickUpRefusal = "Не удаётся подобрать";
        public const string ToolRefusal = "Нужен каменный молот";

        private sealed class Marker
        {
            public VisualElement Root;
            public Label Label;
            public MotionHandle Handle;
            public Action Done;

            public void Apply(float t)
            {
                Root.style.scale = new Scale(Vector3.one * Mathf.LerpUnclamped(0.6f, 1.15f, t));
                Root.style.opacity = 1f - t * t;
            }

            public void Hide()
            {
                Handle = default;
                UiKit.Show(Root, false);
            }
        }

        private sealed class Flyer
        {
            public VisualElement Root;
            public Image Image;
            public MotionHandle Handle;
            public Vector2 From;
            public Vector2 To;
            public Action Done;

            public void Apply(float t)
            {
                Vector2 position = Vector2.Lerp(From, To, t);
                position.y -= Mathf.Sin(t * Mathf.PI) * FlightArc;
                Root.style.left = position.x;
                Root.style.top = position.y;
                Root.style.scale = new Scale(Vector3.one * Mathf.Lerp(1f, 0.6f, t));
            }

            public void Hide()
            {
                Handle = default;
                Image.sprite = null;
                UiKit.Show(Root, false);
            }
        }

        private readonly MapGenerator generator;
        private readonly VisualElement root;
        private readonly Marker[] markers = new Marker[MarkerCount];
        private readonly Flyer[] flyers = new Flyer[FlyerCount];
        private int markerCursor;
        private int flyerCursor;

        public WorldEditFeedback(MapGenerator generator, VisualElement parent)
        {
            this.generator = generator;
            root = parent;
            for (int i = 0; i < MarkerCount; i++)
            {
                var marker = markers[i] = new Marker();
                marker.Root = UiKit.Box(parent, "hud-marker");
                marker.Root.pickingMode = PickingMode.Ignore;
                marker.Label = UiStyle.Reading(UiKit.Text(marker.Root, "", "hud-refusal"));
                marker.Done = marker.Hide;
                marker.Hide();
            }
            for (int i = 0; i < FlyerCount; i++)
            {
                var flyer = flyers[i] = new Flyer();
                flyer.Image = UiKit.Add(parent, new Image { pickingMode = PickingMode.Ignore }, "hud-flyer");
                flyer.Root = flyer.Image;
                flyer.Done = flyer.Hide;
                flyer.Hide();
            }
        }

        public static string ReasonOf(byte edit, byte placement)
        {
            switch ((WorldEditResult)edit)
            {
                case WorldEditResult.NoObject: return "Здесь ничего нет";
                case WorldEditResult.NotPickable: return "Не удаётся подобрать";
                case WorldEditResult.NeedsTool: return ToolRefusal;
                case WorldEditResult.UnknownObject: return "Неизвестный объект";
                case WorldEditResult.NotPlaceable: return "Не удаётся поставить";
                case WorldEditResult.NotOwned: return "Чужой предмет";
                case WorldEditResult.FellApart: return "Предмет рассыпался";
                case WorldEditResult.Supported: return "Сверху стоит блок";
                case WorldEditResult.Rejected: return PlacementReason((PlacementResult)placement);
                default: return "Нет разрешения";
            }
        }

        public static string PlacementReason(PlacementResult placement)
        {
            switch (placement)
            {
                case PlacementResult.NoChunk: return "Область не загружена";
                case PlacementResult.OutOfBounds: return "За границей мира";
                case PlacementResult.Occupied: return "Место занято";
                case PlacementResult.UpperLevelOccupied: return "Сверху препятствие";
                case PlacementResult.CrossChunk: return "На границе чанка";
                case PlacementResult.TooManyCells: return "Слишком большой объект";
                case PlacementResult.InvalidLevels: return "Не та высота";
                case PlacementResult.ChunkFull: return "Здесь нет места";
                default: return "Нет разрешения";
            }
        }

        public void Refused(long cell, string reason)
        {
            UISoundSystem.Instance?.PlayDeny();
            if (!TryProject(cell, out Vector2 screen)) return;

            Marker marker = markers[markerCursor];
            markerCursor = (markerCursor + 1) % MarkerCount;
            marker.Handle.TryCancel();

            UiKit.Set(marker.Label, reason, 96);
            marker.Root.style.left = screen.x;
            marker.Root.style.top = screen.y;
            UiKit.Show(marker.Root, true);
            marker.Handle = LMotion.Create(0f, 1f, MarkerDuration)
                .WithEase(Ease.OutQuad)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithImmediateBind()
                .WithOnComplete(marker.Done)
                .Bind(marker, static (t, m) => m.Apply(t));
        }

        public void FlyIcon(long cell, Sprite icon, VisualElement target)
        {
            if (icon == null || target == null || !TryProject(cell, out Vector2 from)) return;

            Vector2 to = target.worldBound.center;
            Flyer flyer = flyers[flyerCursor];
            flyerCursor = (flyerCursor + 1) % FlyerCount;
            flyer.Handle.TryCancel();

            flyer.Image.sprite = icon;
            flyer.From = from;
            flyer.To = to;
            UiKit.Show(flyer.Root, true);
            flyer.Handle = LMotion.Create(0f, 1f, FlightDuration)
                .WithEase(Ease.InOutQuad)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithImmediateBind()
                .WithOnComplete(flyer.Done)
                .Bind(flyer, static (t, f) => f.Apply(t));
        }

        private bool TryProject(long cell, out Vector2 screen)
        {
            screen = default;
            Camera cam = Camera.main;
            if (cam == null || generator == null) return false;

            Vector3 world = generator.GetRealPosition(cell);
            world.x += MapGenerator.BuildScale * 0.5f;
            world.z += MapGenerator.BuildScale * 0.5f;
            world.y += 0.5f;

            Vector3 point = cam.WorldToScreenPoint(world);
            if (point.z <= 0f) return false;

            screen = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(point.x, Screen.height - point.y));
            return true;
        }

        public void Dispose()
        {
            foreach (var marker in markers) marker.Handle.TryCancel();
            foreach (var flyer in flyers) flyer.Handle.TryCancel();
        }
    }
}
