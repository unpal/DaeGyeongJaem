public static class RoundRules
{
    public const int ButtonCount = 4;
    public const float ButtonSeconds = 7f;
    public const float ReviveSeconds = 10f;
    public const float DownedSeconds = 60f;
    public const float ProtectionSeconds = 3f;
    public const float EscapeSeconds = 120f;

    public static float SprintMultiplier(bool seeker) => seeker ? 1.3f : 1f;
    public static float StaminaCost(float cost, bool seeker) => seeker ? cost / 1.5f : cost;

    public static int Press(int mask, int number) =>
        number >= 1 && number <= ButtonCount ? mask | (1 << (number - 1)) : mask;

    public static bool AllPressed(int mask) => mask == (1 << ButtonCount) - 1;

    public enum Action { Continue, OpenPortal, Finish, Timeout }

    public static Action Evaluate(int active, int downed, bool allPressed, bool open, bool expired)
    {
        if (open && expired) return Action.Timeout;
        if (active == 0 && downed == 0) return Action.Finish;
        if (!open && (active == 1 || allPressed)) return Action.OpenPortal;
        return Action.Continue;
    }
}
