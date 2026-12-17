using FluentAssertions;
using WordQuest.Domain.Text;

namespace WordQuest.Tests.Text;

public class PluralizerTests
{
    [Theory]
    [InlineData(1, "слово")]
    [InlineData(21, "слово")]
    [InlineData(101, "слово")]
    [InlineData(1001, "слово")]
    [InlineData(2, "слова")]
    [InlineData(3, "слова")]
    [InlineData(4, "слова")]
    [InlineData(22, "слова")]
    [InlineData(102, "слова")]
    [InlineData(0, "слів")]
    [InlineData(5, "слів")]
    [InlineData(11, "слів")]
    [InlineData(12, "слів")]
    [InlineData(13, "слів")]
    [InlineData(14, "слів")]
    [InlineData(25, "слів")]
    [InlineData(111, "слів")]
    [InlineData(112, "слів")]
    [InlineData(114, "слів")]
    [InlineData(121, "слово")]
    [InlineData(100, "слів")]
    public void Words_ProducesCorrectUkrainianForm(int n, string expectedForm)
    {
        Pluralizer.Words(n).Should().Be($"{n} {expectedForm}");
        Pluralizer.GetFormIndex(n).Should().Be(expectedForm == "слово" ? 0 : expectedForm == "слова" ? 1 : 2);
    }

    [Fact]
    public void NegativeNumbers_UseAbsoluteValue()
    {
        Pluralizer.GetFormIndex(-1).Should().Be(0);
        Pluralizer.GetFormIndex(-2).Should().Be(1);
        Pluralizer.GetFormIndex(-5).Should().Be(2);
        Pluralizer.GetFormIndex(-21).Should().Be(0);
    }

    [Fact]
    public void DictionaryHelpers_UseCorrectForms()
    {
        Pluralizer.Cards(1).Should().Be("1 картка");
        Pluralizer.Cards(3).Should().Be("3 картки");
        Pluralizer.Cards(5).Should().Be("5 карток");
        Pluralizer.Days(11).Should().Be("11 днів");
        Pluralizer.Days(22).Should().Be("22 дні");
        Pluralizer.Reviews(2).Should().Be("2 повторення");
        Pluralizer.Reviews(5).Should().Be("5 повторень");
        Pluralizer.Points(1).Should().Be("1 очко");
        Pluralizer.Crystals(2).Should().Be("2 кристали");
        Pluralizer.Decks(5).Should().Be("5 колод");
        Pluralizer.Minutes(1).Should().Be("1 хвилина");
        Pluralizer.Seconds(2).Should().Be("2 секунди");
        Pluralizer.Sessions(3).Should().Be("3 сесії");
        Pluralizer.Books(1).Should().Be("1 книга");
        Pluralizer.Achievements(2).Should().Be("2 досягнення");
        Pluralizer.Freezes(2).Should().Be("2 заморозки");
    }

    [Fact]
    public void Plural_SelectsAmongCustomForms()
    {
        Pluralizer.Plural(1, "one", "few", "many").Should().Be("one");
        Pluralizer.Plural(2, "one", "few", "many").Should().Be("few");
        Pluralizer.Plural(5, "one", "few", "many").Should().Be("many");
    }

    [Fact]
    public void Format_IncludesNumberAndForm()
    {
        Pluralizer.Format(42, "a", "b", "c").Should().Be("42 b");
    }
}
