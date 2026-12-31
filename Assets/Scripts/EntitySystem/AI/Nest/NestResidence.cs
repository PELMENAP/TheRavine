public struct NestResidence
{
    public int ColonyId;
    public float Seconds;

    public bool Step(int colonyIdHere, float dt, float requiredSeconds)
    {
        if (colonyIdHere == 0 || !(requiredSeconds > 0f))
        {
            ColonyId = 0;
            Seconds = 0f;
            return false;
        }
        if (colonyIdHere != ColonyId)
        {
            ColonyId = colonyIdHere;
            Seconds = 0f;
        }
        if (Seconds < requiredSeconds)
        {
            Seconds += dt;
            if (Seconds > requiredSeconds) Seconds = requiredSeconds;
        }
        return Reached(Seconds, requiredSeconds);
    }

    public static bool Reached(float seconds, float requiredSeconds) => seconds >= requiredSeconds;

    public void Reset()
    {
        ColonyId = 0;
        Seconds = 0f;
    }
}
