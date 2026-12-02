using System.ComponentModel.DataAnnotations;
using api.DTOs;
using api.Models.Enums;

namespace api.Tests.Unit;

// The data annotations the REST endpoints rely on for accounts and entries.
public class AccountingDtoValidationTests
{
    private static bool IsValid(object dto) =>
        Validator.TryValidateObject(dto, new ValidationContext(dto), [], validateAllProperties: true);

    private static PostEntryRequestDto EntryDto(string title = "Compra", string? description = null, params EntryLineRequestDto[] lines) => new()
    {
        Title = title,
        Description = description,
        Date = DateTimeOffset.UtcNow,
        EntryLines = lines.Length > 0 ? lines : [Line(10, EntryLineType.Debit), Line(10, EntryLineType.Credit)],
    };

    private static EntryLineRequestDto Line(decimal amount, EntryLineType type) =>
        new() { AccountId = Guid.NewGuid(), Amount = amount, Type = type };

    [Theory]
    [InlineData("Caja", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void PostAccountRequestDto_Name_IsRequired(string name, bool expected)
    {
        Assert.Equal(expected, IsValid(new PostAccountRequestDto { Name = name, Nature = NatureType.Asset }));
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void PostAccountRequestDto_Name_MaxLength100(int length, bool expected)
    {
        Assert.Equal(expected, IsValid(new PostAccountRequestDto { Name = new string('a', length), Nature = NatureType.Asset }));
    }

    [Theory]
    [InlineData(0.01, true)]
    [InlineData(1_000_000, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(0.009, false)]
    public void EntryLineRequestDto_Amount_AtLeastOneCent(double amount, bool expected)
    {
        Assert.Equal(expected, IsValid(Line((decimal)amount, EntryLineType.Debit)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(200, true)]
    [InlineData(0, false)]
    [InlineData(201, false)]
    public void PostEntryRequestDto_Title_Between1And200(int length, bool expected)
    {
        Assert.Equal(expected, IsValid(EntryDto(new string('t', length))));
    }

    [Fact]
    public void PostEntryRequestDto_WhitespaceTitle_IsInvalid()
    {
        Assert.False(IsValid(EntryDto("   ")));
    }

    [Theory]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void PostEntryRequestDto_Description_Max1000(int length, bool expected)
    {
        Assert.Equal(expected, IsValid(EntryDto(description: new string('d', length))));
    }

    [Fact]
    public void PostEntryRequestDto_NoLines_IsInvalid()
    {
        var dto = EntryDto();
        dto.EntryLines = [];

        Assert.False(IsValid(dto));
    }

    [Fact]
    public void PutEntryRequestDto_HasTheSameRulesAsPost()
    {
        PutEntryRequestDto Put(string title, string? description, int lines) => new()
        {
            Title = title,
            Description = description,
            Date = DateTimeOffset.UtcNow,
            EntryLines = Enumerable.Range(0, lines).Select(_ => Line(1, EntryLineType.Debit)).ToList(),
        };

        Assert.True(IsValid(Put("Ok", null, 2)));
        Assert.False(IsValid(Put("", null, 2)));
        Assert.False(IsValid(Put(new string('t', 201), null, 2)));
        Assert.False(IsValid(Put("Ok", new string('d', 1001), 2)));
        Assert.False(IsValid(Put("Ok", null, 0)));
    }

    [Fact]
    public void PostBulkEntryRequestDto_EmptyEntries_IsInvalid()
    {
        Assert.False(IsValid(new PostBulkEntryRequestDto { Entries = [] }));
        Assert.True(IsValid(new PostBulkEntryRequestDto { Entries = [EntryDto()] }));
    }

    [Theory]
    [InlineData(0, 20, 0)]
    [InlineData(1, 20, 1)]
    [InlineData(20, 20, 1)]
    [InlineData(21, 20, 2)]
    [InlineData(5, 0, 0)]
    public void GetEntriesResponseDto_TotalPages(int total, int pageSize, int expected)
    {
        var dto = new GetEntriesResponseDto { Entries = [], Page = 1, PageSize = pageSize, TotalCount = total };

        Assert.Equal(expected, dto.TotalPages);
    }
}
