using MemoryPack;

[MemoryPackable]
public partial class SerializableInventorySlot
{
    public string title;
    public int amount;
    public bool isEmpty;
    public int maxStack;
    // The quality of the units (ItemQuality); a save from before it reads as sound.
    public byte flaw;
    public byte defect;

    public SerializableInventorySlot()
    {
        isEmpty = true;
        title = "";
        amount = 0;
    }

    public void SetEmpty()
    {
        isEmpty = true;
        title = "";
        amount = 0;
        maxStack = 0;
        flaw = 0;
        defect = 0;
    }

    public void Set(string id, int amt, byte unitFlaw = 0, byte unitDefect = 0)
    {
        isEmpty = false;
        title = id;
        amount = amt;
        maxStack = 0;
        flaw = unitFlaw;
        defect = unitDefect;
    }
}