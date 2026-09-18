namespace Danka.NET.Domain.Dates;

public static class AgeCalculator
{
    public static AgeResult Calculate(HistoricalDate? birth, HistoricalDate death)
    {
        if (birth is null) return new(null, "BirthDateMissing");
        if (death is null) return new(null, "DeathDateMissing");
        if (birth.VerificationStatus != VerificationStatus.Confirmed) return new(null, "BirthDateNotConfirmed");
        if (death.VerificationStatus != VerificationStatus.Confirmed) return new(null, "DeathDateNotConfirmed");
        var birthDate = birth.GetDateOrNull();
        var deathDate = death.GetDateOrNull();
        if (birthDate is null) return new(null, "BirthDateIncompleteOrInvalid");
        if (deathDate is null) return new(null, "DeathDateIncompleteOrInvalid");
        if (birthDate > deathDate) return new(null, "DeathBeforeBirth");

        var years = deathDate.Value.Year - birthDate.Value.Year;
        if (deathDate.Value < birthDate.Value.AddYears(years)) years--;
        return new(years, null);
    }
}
