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

    public const string Unknown = "Читаем летопись";
    public const string NoHeir = "Если тело погибнет сейчас, род прервётся. Навыки, деньги, колония и летопись будут потеряны.";
    public const string NoHeirAdvice = "Ухаживайте у гнезда со свободным местом. Живой потомок продолжит род.";
    public const string HeirKeeps = "Вам достанутся навыки и колония потомка. Деньги и летопись сохранятся, вещи останутся на месте гибели.";

    // In the order of the Deed enum.
    private static readonly Row[] Rows =
    {
        new("Принятие в колонию", "Оставайтесь у гнезда до принятия в колонию. Оно согреет ночью, поможет восстановиться и поделится едой."),
        new("Вклад в гнездо", "Принесите топливо, пищу или камень. Сытая колония в тепле переживёт зиму, а труд поможет найти пару."),
        new("Помощь голодным", "Принесите еду в гнездо, когда запасы почти иссякли"),
        new("Первая стена", "Поставьте блок постройки колонии. Стены защищают запасы от набегов, а спящих от холода."),
        new("Первая охота", "Сразите мелкое существо поблизости. Мясо прокормит, когда ничего не растёт."),
        new("Рождение детёныша", "Ухаживайте у гнезда, пока хватает здоровья и сил. Лишь потомок продолжит род."),
        new("Наследование", "Продолжите жизнь в теле потомка после гибели"),
        new("Первая зимовка", "Переживите зиму. Она отнимает тепло у всех, кто спит снаружи."),
        new("Выздоровление", "Переболейте и поправьтесь. Тело запомнит штамм."),
        new("На грани", "Восстановитесь, когда здоровья почти не осталось"),
        new("Дальний путь", "Уйдите далеко от гнезда и вернитесь"),
        new("Влияние на закон", "Заплатите колонии за поддержку, отклонение или предложение закона. Законы действуют на всех."),
        new("Смерть от старости", "Проживите полный век и оставьте потомка"),
        new("Непрерывный род", "Передайте жизнь потомкам несколько раз подряд"),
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

    public static string Summary(in ChronicleEvent e) => $"Поколение {e.Generation}   Свершения {Done(e.Deeds)} из {Rows.Length}";

    public static string Stake(in ChronicleEvent e)
    {
        if (e.Descendants <= 0) return NoHeir;
        string living = "Живых потомков — " + e.Descendants;
        return $"{living}. При гибели вы перейдёте в тело ближайшего потомка в {(int)e.HeirDistance} м.";
    }

    public static string Advice(in ChronicleEvent e) => e.Descendants <= 0 ? NoHeirAdvice : HeirKeeps;

    // What a line does once in a generation or less often.
    public static bool IsGreat(byte deed) => (Deed)deed is Deed.Child or Deed.BloodPassed or Deed.Winter or Deed.GreyHair or Deed.DeepLine;

    public static string Recorded(byte deed) => deed < Rows.Length ? "Летопись · " + Rows[deed].Name : string.Empty;
}
