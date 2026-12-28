namespace Fm27Editor.Core.Players;

/// <summary>Storage units for the supported contract clauses. Unmapped clauses remain readable, not writable.</summary>
public static class ContractTermRules
{
    public static bool IsPercentage(short type) => type is 3 or 4 or 5 or 8 or 9 or 14 or 15 or 21;
    public static bool HasValue(short type) => type == 9 || !IsPercentage(type) && type is not (7 or 11 or 12 or 22 or 29);
    public static bool IsMoney(short type) => HasValue(type);
    public static bool HasParameter(short type) => IsPercentage(type) || type is 10 or 11 or 13 or 19 or 22 or 29 or 40 or 41;

    // Legacy editors stored percentages in the first column. Preserve read compatibility.
    public static int Amount(ContractTerm term) =>
        IsPercentage(term.Type) && term.Type != 9 && term.Parameter == -1 && term.Value is >= 0 and <= 100
            ? term.Value : IsPercentage(term.Type) || term.Type == 29 ? term.Parameter : term.Value;

    public static int UnusedValue(short type) => IsPercentage(type) || type == 29 ? 0 : -1;
    public static bool IsKnown(short type) => type is 0 or 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 19 or 21 or 22 or 29 or 30 or 32 or 33 or 34 or 37 or 38 or 39 or 40 or 41;

    public static void Validate(short type, int value, short parameter)
    {
        if (!IsKnown(type)) throw new InvalidOperationException("This clause type is not verified for editing");
        if (HasValue(type) ? value < 0 : value != -1 && value != UnusedValue(type))
            throw new ArgumentOutOfRangeException(nameof(value), "Invalid value for this clause type");
        if (type == 9 && value > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(value), "Original transfer fee exceeds the game limit");
        bool valid = type switch
        {
            _ when IsPercentage(type) => parameter is >= 0 and <= 100,
            29 => parameter is >= 1 and <= 3,
            _ => HasParameter(type) ? parameter >= 1 : parameter == -1,
        };
        if (!valid)
            throw new ArgumentOutOfRangeException(IsPercentage(type) ? "percentage" : type == 29 ? "promotionYears" : nameof(parameter),
                "Invalid parameter for this clause type");
    }
}
