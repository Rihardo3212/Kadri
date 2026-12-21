namespace Kadri.Core.Dates;

internal static class DateRules
{
    public const int EarliestYear = 1980;

    /// <summary>Dates before 1980 or in the future are ignored (PLAN.md 5.3).</summary>
    public static bool IsPlausible(DateTime value, DateTime nowLocal) =>
        value.Year >= EarliestYear && value <= nowLocal;

    public static DateTime? Plausible(DateTime value, DateTime nowLocal) =>
        IsPlausible(value, nowLocal) ? DateTime.SpecifyKind(value, DateTimeKind.Unspecified) : null;
}
