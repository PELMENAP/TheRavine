using TheRavine.EntityControl;

// Texts of the chronicle window. Every deed says how it is done and what it gives the body that does it.
public static class ChronicleView
{
    public readonly struct Row
    {
        public readonly string Name;
        public readonly string Way;

        public Row(string name, string way)
        {
            Name = name;
            Way = way;
        }
    }

    public const string Unknown = "Reading the line";
    public const string NoHeir = "If this body dies now, the line ends: skills, money, colony and this chronicle are lost.";
    public const string NoHeirAdvice = "Court at a nest with a free place. A living descendant carries the line on.";
    public const string HeirKeeps = "You keep its skills, its colony, your money and this chronicle. What you carry drops where you die.";

    // In the order of the Deed enum.
    private static readonly Row[] Rows =
    {
        new("Taken in", "Stay by a nest until it takes you in: it warms you at night, heals your rest and shares its food."),
        new("Carried for the nest", "Give it fuel, food or stone. A fed and warm colony lives through winter, and it rates its suitors by their work."),
        new("Fed the starving", "Bring food to your nest while its store is almost empty."),
        new("Raised a wall", "Place a cell of a colony building. Walls keep raiders off the store and the cold off the sleepers."),
        new("First hunt", "Strike down a small creature within reach. Meat feeds when nothing grows."),
        new("Left a child", "Court at your nest while you are healthy and fed. A child is the only way past your own death."),
        new("Passed into a descendant", "Die while a descendant lives and go on in its body."),
        new("Saw the winter out", "Live through a winter. It drains the warmth of everybody who sleeps outside."),
        new("Outlived a sickness", "Fall ill and recover. The body remembers the strain."),
        new("Back from the edge", "Recover after your health was almost gone."),
        new("The far trail", "Go far from your nest and come back to it."),
        new("Moved a law", "Pay a colony to back, oppose or propose a law. Laws change the rules for every creature."),
        new("Died of old age", "Let a body live its whole life and leave a descendant."),
        new("Unbroken line", "Pass the line on again and again without losing it."),
    };

    public static int Count => Rows.Length;

    public static ref readonly Row Of(Deed deed) => ref Rows[(int)deed];

    public static int Done(uint deeds)
    {
        int n = 0;
        for (int i = 0; i < Rows.Length; i++)
            if (LineChronicle.Has(deeds, (Deed)i)) n++;
        return n;
    }

    public static string Summary(in ChronicleEvent e) => $"Generation {e.Generation}   {Done(e.Deeds)} of {Rows.Length} deeds";

    public static string Stake(in ChronicleEvent e)
    {
        if (e.Descendants <= 0) return NoHeir;
        string living = e.Descendants == 1 ? "1 living descendant" : e.Descendants + " living descendants";
        return $"{living}. If this body dies now, you go on in the nearest one, {(int)e.HeirDistance}m away.";
    }

    public static string Advice(in ChronicleEvent e) => e.Descendants <= 0 ? NoHeirAdvice : HeirKeeps;

    // What a line does once in a generation or less often.
    public static bool IsGreat(byte deed) => (Deed)deed is Deed.Child or Deed.BloodPassed or Deed.Winter or Deed.GreyHair or Deed.DeepLine;

    public static string Recorded(byte deed) => deed < Rows.Length ? "Chronicle: " + Rows[deed].Name : string.Empty;
}
