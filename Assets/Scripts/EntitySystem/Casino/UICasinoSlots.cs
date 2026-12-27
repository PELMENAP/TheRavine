using UnityEngine;
using UnityEngine.UIElements;

public class UICasinoSlots : MonoBehaviour
{
    private UiLayer layer;
    private readonly Image[] helpImages = new Image[12];
    private readonly Label[] helpText = new Label[12];

    private void OnDisable()
    {
        layer?.Dispose();
        layer = null;
    }

    private void Build()
    {
        layer = new UiLayer("Overlay", 90);
        var window = UiKit.Window(layer.Root, "payout");
        var list = UiKit.Scroll(window);
        for (int i = 0; i < helpImages.Length; i++)
        {
            var row = UiKit.Box(list, "ui-row");
            helpImages[i] = UiKit.Add(row, new Image(), "payout-icon");
            helpText[i] = UiKit.Text(row, "");
        }
        UiKit.Press(window, "Закрыть", () => UiKit.Show(layer.Root, false));
    }

    // pays are the rules' table; scale is the bet step times the payout factor of the level.
    public void FillTheHelp(CasinoSlotPref currentPref, int[] pays, float scale)
    {
        if (layer == null) Build();
        UiKit.Show(layer.Root, true);
        for(byte i = 0; i < 10; i++)
        {
            helpImages[i].sprite = currentPref.slotCells[i].sprite;
            helpText[i].text = $"x2 - {Scaled(pays, i, 0, scale)} \n x3 - {Scaled(pays, i, 1, scale)} \n x4 - {Scaled(pays, i, 2, scale)} \n x5 - {Scaled(pays, i, 3, scale)}";
        }

        helpImages[10].sprite = currentPref.slotCells[10].sprite;
        helpText[10].text = $"x2 - {pays[40]} bonus games \n x3 - {pays[41]} bonus games \n x4 - {pays[42]} bonus games \n x5 - {pays[43]} bonus games";

        helpImages[11].sprite = currentPref.slotCells[11].sprite;
        helpText[11].text = "can substitute others  \n x5 - " + (int)(1000 * scale);
    }

    private static int Scaled(int[] pays, int symbol, int column, float scale) => (int)(pays[symbol * 4 + column] * scale);
}
