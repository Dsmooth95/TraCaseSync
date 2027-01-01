using TraCaseSync.Core;

namespace TraCaseSync.Tests;

public class MapperTests
{
    [Theory]
    [InlineData(" lgx-10045 ", "LGX-10045")]
    [InlineData("LGX-10046", "LGX-10046")]
    [InlineData("10047", "LGX-10047")]
    public void Normalizes_case_number(string raw, string expected) =>
        Assert.Equal(expected, Success(TestHost.Case(number: raw)).LogicsCaseId);

    [Theory]
    [InlineData("  mORGAN    fakeMAN ", "mORGAN fakeMAN")]
    [InlineData("Test\t\tPerson", "Test Person")]
    public void Collapses_name_whitespace(string raw, string expected) =>
        Assert.Equal(expected, Success(TestHost.Case(name: raw)).ClientFullName);

    [Theory]
    [InlineData("$12,500.00", 12500)]
    [InlineData("12500", 12500)]
    [InlineData("12,500.5", 12500.5)]
    public void Parses_amount(string raw, double expected) =>
        Assert.Equal((decimal)expected, Success(TestHost.Case(amount: raw)).TaxDebtAmount);

    [Theory]
    [InlineData("OPEN", CaseStatus.New)]
    [InlineData("PEND", CaseStatus.Verified)]
    [InlineData("ASGN", CaseStatus.Assigned)]
    [InlineData("CLSD", CaseStatus.Closed)]
    public void Maps_status(string raw, CaseStatus expected) =>
        Assert.Equal(expected, Success(TestHost.Case(status: raw)).Status);

    [Theory]
    [InlineData("AG-07", "AG-07")]
    [InlineData("", null)]
    public void Maps_agent(string raw, string? expected) =>
        Assert.Equal(expected, Success(TestHost.Case(agent: raw)).AssignedAgentId);

    [Theory]
    [InlineData("LGX-ABC", "Test Person", "100", "OPEN", "2025-01-01", "invalid case number")]
    [InlineData("", "Test Person", "100", "OPEN", "2025-01-01", "invalid case number")]
    [InlineData("LGX-1", "   ", "100", "OPEN", "2025-01-01", "empty client name")]
    [InlineData("LGX-1", "Test Person", "abc", "OPEN", "2025-01-01", "debt amount is not a number")]
    [InlineData("LGX-1", "Test Person", "", "OPEN", "2025-01-01", "debt amount is not a number")]
    [InlineData("LGX-1", "Test Person", "0", "OPEN", "2025-01-01", "debt amount is not positive")]
    [InlineData("LGX-1", "Test Person", "-5", "OPEN", "2025-01-01", "debt amount is not positive")]
    [InlineData("LGX-1", "Test Person", "100", "XX", "2025-01-01", "unknown status code")]
    [InlineData("LGX-1", "Test Person", "100", "OPEN", "not-a-date", "invalid last modified date")]
    [InlineData("LGX-1", "Test Person", "100", "OPEN", "2025-13-40", "invalid last modified date")]
    public void Rejects_bad_input(string number, string name, string amount, string status, string modified, string reason)
    {
        var result = CaseMapper.Map(TestHost.Case(number, name, amount, status, modified: modified));

        Assert.Equal([reason], Assert.IsType<MapResult.Failure>(result).Reasons);
    }

    [Fact]
    public void Hash_ignores_formatting_and_detects_changes()
    {
        var baseline = Success(TestHost.Case(amount: "12500")).ContentHash;

        Assert.Equal(baseline, Success(TestHost.Case(amount: "$12,500.00")).ContentHash);
        Assert.NotEqual(baseline, Success(TestHost.Case(amount: "12501")).ContentHash);
    }

    private static CrmCaseDto Success(LegacyCase source) =>
        Assert.IsType<MapResult.Success>(CaseMapper.Map(source)).Case;
}
