using UnityEngine;
using UnityEngine.UIElements;
using static SlavicMotifs.Palette;

// Temporary printer's mark for the title screen. Coordinates are half of a 360 x 176 cut.
public static class RavineMark
{
    public static void Draw(MeshGenerationContext context)
    {
        Rect rect = context.visualElement.contentRect;
        float unit = Mathf.Min(rect.width / 360f, rect.height / 176f);
        if (!(unit > 0f)) return;
        var origin = new Vector2(rect.center.x, rect.center.y - 88f * unit);
        Half(context.painter2D, origin, unit, -1);
        Half(context.painter2D, origin, unit, 1);
    }

    private static void Half(Painter2D pen, Vector2 origin, float unit, int side)
    {
        Vector2 At(float x, float y) => origin + new Vector2(x * side, y) * unit;
        void Move(float x, float y)
        {
            pen.BeginPath();
            pen.MoveTo(At(x, y));
        }
        void To(float x, float y) => pen.LineTo(At(x, y));
        void Bow(float a, float b, float c, float d, float x, float y) =>
            pen.BezierCurveTo(At(a, b), At(c, d), At(x, y));
        void Fill(Color color)
        {
            pen.ClosePath();
            pen.fillColor = color;
            pen.Fill();
        }
        void Trace(Color color, float width)
        {
            pen.strokeColor = color;
            pen.lineWidth = width * unit;
            pen.Stroke();
        }

        // Two banks around a single seed. The roots cut the same steps as the rock.
        Move(0, 0); To(34, 34); To(34, 51); To(57, 28); To(80, 51);
        Bow(114, 55, 134, 31, 159, 9); Bow(162, 51, 148, 79, 120, 97);
        To(178, 104); To(143, 126); To(100, 126); To(100, 134); To(64, 134);
        To(64, 144); To(36, 144); To(0, 176); Fill(Obsidian);

        Move(0, 6); To(27, 33); To(0, 60); Fill(Crimson);
        Move(0, 14); To(5, 28); To(19, 33); To(5, 38); To(0, 52); Fill(Bone);
        Move(0, 27); To(5, 33); To(0, 39); Fill(CrimsonDeep);

        // Crown, buds and the descending watercourse.
        Move(0, 49); To(3, 54); To(3, 71); To(24, 50); To(24, 61);
        To(3, 82); To(3, 98); To(35, 66); To(35, 78); To(3, 110);
        To(3, 122); To(21, 104); To(21, 114); To(0, 135); Fill(Bone);
        Move(10, 78); To(10, 88); To(23, 75); To(23, 65); Fill(Crimson);
        Move(23, 91); To(50, 64); To(50, 78); To(23, 105); Fill(Crimson);
        Move(0, 143); To(22, 121); To(38, 121); To(48, 111); To(60, 111);
        To(44, 127); To(25, 127); To(0, 152); Fill(Gold);
        Move(0, 160); To(28, 132); To(56, 132); To(67, 121); To(88, 121);
        To(84, 125); To(69, 125); To(57, 137); To(31, 137); To(0, 168); Fill(Bone);

        // Facing birds with a hooked beak and three swept flight feathers.
        Move(32, 63); To(48, 48); Bow(60, 34, 77, 47, 74, 62);
        Bow(73, 71, 65, 75, 67, 81); Bow(86, 61, 118, 63, 151, 26);
        Bow(145, 62, 126, 91, 94, 98); Bow(70, 114, 46, 99, 55, 74);
        Bow(59, 64, 65, 58, 56, 55); To(49, 56); Fill(Bone);
        Move(52, 45); To(45, 37); To(56, 40); To(61, 33); To(64, 42); Fill(Crimson);
        Move(58, 49); To(61, 46); To(64, 49); To(61, 52); Fill(Obsidian);
        Move(73, 90); Bow(90, 68, 118, 69, 142, 43);
        Bow(126, 72, 92, 83, 73, 90); Fill(Crimson);
        Move(85, 92); Bow(106, 84, 121, 76, 134, 63);
        Bow(122, 82, 102, 91, 85, 92); Fill(Obsidian);
        Move(68, 89); Bow(55, 85, 74, 62, 67, 55); Trace(CrimsonDeep, 2);
        Move(77, 104); Bow(100, 100, 125, 92, 166, 106);
        Bow(131, 105, 117, 129, 77, 104); Fill(Crimson);
        Move(89, 106); Bow(108, 111, 130, 102, 141, 105); Trace(Bone, 2);

        // Reverse curls and berries, cut out of the spaces above the wings.
        Move(83, 57); Bow(116, 35, 76, 13, 77, 34); Bow(78, 42, 88, 42, 86, 35); Trace(Bone, 2);
        Move(104, 49); Bow(112, 31, 128, 28, 137, 13); Bow(137, 30, 122, 41, 104, 49); Fill(Bone);
        Move(108, 31); To(101, 22); To(108, 13); To(115, 22); Fill(Crimson);
        Move(32, 116); To(42, 95); To(51, 104); Fill(Bone);
        Move(62, 104); To(69, 111); To(62, 118); To(55, 111); Fill(Crimson);
    }
}
