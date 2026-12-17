using FluentAssertions;
using WordQuest.Application.Study;

namespace WordQuest.Tests.Study;

public class AnswerCheckerTests
{
    [Theory]
    [InlineData("  Hello  ", "hello")]
    [InlineData("Hello!", "hello")]
    [InlineData("Don’t", "don't")]
    [InlineData("don`t", "don't")]
    [InlineData("  many   spaces   here  ", "many spaces here")]
    [InlineData("слово\u00A0слово", "слово слово")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    [InlineData("???", "")]
    public void Normalize_TrimsCasePunctuationAndSpaces(string? input, string expected)
    {
        AnswerChecker.Normalize(input).Should().Be(expected);
    }

    [Fact]
    public void SplitVariants_SplitsBySeparatorsAndTrims()
    {
        var variants = AnswerChecker.SplitVariants("кіт, собака; птах / кінь\nриба").ToList();

        variants.Should().Equal("кіт", "собака", "птах", "кінь", "риба");
    }

    [Fact]
    public void SplitVariants_AddsInfinitiveWithoutTo()
    {
        var variants = AnswerChecker.SplitVariants("to run, to swim").ToList();

        variants.Should().Equal("to run", "run", "to swim", "swim");
    }

    [Fact]
    public void SplitVariants_EmptyInput_ReturnsNothing()
    {
        AnswerChecker.SplitVariants(null).Should().BeEmpty();
        AnswerChecker.SplitVariants("   ").Should().BeEmpty();
    }

    [Theory]
    [InlineData("", "", 0)]
    [InlineData("abc", "", 3)]
    [InlineData("", "abc", 3)]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("flaw", "lawn", 2)]
    [InlineData("слово", "слово", 0)]
    [InlineData("слово", "слава", 2)]
    [InlineData("abc", "abc", 0)]
    [InlineData("book", "back", 2)]
    public void Levenshtein_ComputesEditDistance(string a, string b, int expected)
    {
        AnswerChecker.Levenshtein(a, b).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 0)]
    [InlineData(4, 1)]
    [InlineData(8, 1)]
    [InlineData(9, 2)]
    [InlineData(20, 2)]
    public void AllowedTypos_DependsOnLength(int length, int expected)
    {
        AnswerChecker.AllowedTypos(length).Should().Be(expected);
    }

    [Theory]
    [InlineData("cat", "cat", true)]
    [InlineData("cat", "CAT", true)]
    [InlineData("cat", " cat! ", true)]
    [InlineData("cat", "cut", false)]     // довжина 3 → допуск 0
    [InlineData("book", "bok", true)]     // 1 помилка з 1 дозволеної
    [InlineData("book", "boook", true)]   // 1 вставка
    [InlineData("book", "bark", false)]   // 2 заміни > 1
    [InlineData("book", "bork", true)]    // 1 заміна
    [InlineData("book", "box", false)]    // 2 помилки > 1
    [InlineData("beautiful", "beatiful", true)]  // 1 з 2 дозволених
    [InlineData("beautiful", "beutiful", true)]
    [InlineData("beautiful", "btfl", false)]
    [InlineData("кіт, кішка", "кішка", true)]
    [InlineData("run", "to run", false)]
    [InlineData("to run", "run", true)]
    [InlineData("to run", "running", false)]
    [InlineData("cat", "", false)]
    [InlineData("", "cat", false)]
    public void IsTypingCorrect_AllowsTyposByLengthAndVariants(string expected, string actual, bool shouldBeCorrect)
    {
        AnswerChecker.IsTypingCorrect(expected, actual).Should().Be(shouldBeCorrect);
    }

    [Fact]
    public void IsTypingCorrect_ShortWords_RequireExactMatch()
    {
        AnswerChecker.IsTypingCorrect("cat", "cut").Should().BeFalse();
        AnswerChecker.IsTypingCorrect("cat", "cats").Should().BeFalse();
        AnswerChecker.IsTypingCorrect("cat", "cat").Should().BeTrue();
    }

    [Fact]
    public void IsTypingCorrect_LongWords_AllowTwoTypos()
    {
        AnswerChecker.IsTypingCorrect("dictionary", "dictionery").Should().BeTrue();
        AnswerChecker.IsTypingCorrect("dictionary", "dictionry").Should().BeTrue();
        AnswerChecker.IsTypingCorrect("dictionary", "dixxionry").Should().BeFalse();
    }

    [Fact]
    public void IsTypingCorrect_EmptyExpected_IsFalse()
    {
        AnswerChecker.IsTypingCorrect(null, "cat").Should().BeFalse();
        AnswerChecker.IsTypingCorrect("", "cat").Should().BeFalse();
        AnswerChecker.IsTypingCorrect("cat", "   ").Should().BeFalse();
    }

    [Theory]
    [InlineData("кіт", "кіт", true)]
    [InlineData("кіт", " Кіт! ", true)]
    [InlineData("кіт, кішка", "кішка", true)]
    [InlineData("to run", "run", true)]
    [InlineData("to run", "to run", true)]
    [InlineData("кіт", "собака", false)]
    [InlineData("кіт", "", false)]
    [InlineData("", "кіт", false)]
    public void IsChoiceCorrect_MatchesAnyVariantAfterNormalization(string expected, string picked, bool shouldBeCorrect)
    {
        AnswerChecker.IsChoiceCorrect(expected, picked).Should().Be(shouldBeCorrect);
    }

    [Fact]
    public void ChoiceOptionsBuild_ReturnsCorrectPlusDistractors()
    {
        var pool = new[] { "собака", "птах", "риба", "кінь", "жаба" };

        var options = ChoiceOptions.Build("кіт", pool, 4, () => 0.3);

        options.Should().HaveCount(4);
        options.Should().Contain("кіт");
        options.Distinct().Should().HaveCount(4);
        options.Should().OnlyContain(o => pool.Contains(o) || o == "кіт");
    }

    [Fact]
    public void ChoiceOptionsBuild_ExcludesDistractorsEqualToOneOfVariants()
    {
        var pool = new[] { "кіт", "Кіт!", "собака", "птах" };

        var options = ChoiceOptions.Build("кіт", pool, 4, () => 0.4);

        options.Should().HaveCount(3);
        options.Count(o => AnswerChecker.Normalize(o) == "кіт").Should().Be(1);
        options.Should().Contain(new[] { "собака", "птах" });
    }

    [Fact]
    public void ChoiceOptionsBuild_FewerDistractorsThanRequested_ReturnsAvailable()
    {
        var options = ChoiceOptions.Build("кіт", new[] { "собака" }, 4, () => 0.0);

        options.Should().HaveCount(2);
        options.Should().Contain("кіт").And.Contain("собака");
    }

    [Fact]
    public void ChoiceOptionsBuild_IgnoresEmptyAndNullPoolItems()
    {
        var options = ChoiceOptions.Build("кіт", new[] { "", "  ", null!, "собака" }, 4, () => 0.5);

        options.Should().HaveCount(2);
    }

    [Fact]
    public void ChoiceOptionsBuild_EmptyCorrect_ReturnsEmpty()
    {
        ChoiceOptions.Build("", new[] { "a", "b" }).Should().BeEmpty();
        ChoiceOptions.Build("   ", new[] { "a", "b" }).Should().BeEmpty();
        ChoiceOptions.Build(null!, new[] { "a" }).Should().BeEmpty();
    }

    [Fact]
    public void ChoiceOptionsBuild_CountOne_ReturnsOnlyCorrect()
    {
        ChoiceOptions.Build("кіт", new[] { "собака", "птах" }, 1).Should().Equal("кіт");
    }

    [Fact]
    public void ChoiceOptionsBuild_SingleOption_IsCorrect()
    {
        ChoiceOptions.Build("кіт", Array.Empty<string>()).Should().Equal("кіт");
    }

    [Fact]
    public void ChoiceOptionsBuild_IsDeterministicWithFixedRandom()
    {
        var pool = new[] { "a", "b", "c", "d", "e" };

        var first = ChoiceOptions.Build("x", pool, 4, () => 0.25);
        var second = ChoiceOptions.Build("x", pool, 4, () => 0.25);

        first.Should().Equal(second);
    }

    [Fact]
    public void Shuffle_WithCustomRandom_IsStableAndMutatesList()
    {
        var list = new List<int> { 1, 2, 3, 4 };

        ChoiceOptions.Shuffle(list, () => 0.999);

        list.Should().Equal(1, 2, 3, 4);
        ChoiceOptions.Shuffle(list, () => 0.0);
        list.Should().Equal(2, 3, 4, 1);
    }

    [Fact]
    public void Shuffle_EmptyOrSingleList_DoesNothing()
    {
        var empty = new List<int>();
        ChoiceOptions.Shuffle(empty, () => 0.5);
        empty.Should().BeEmpty();

        var single = new List<int> { 7 };
        ChoiceOptions.Shuffle(single, () => 0.5);
        single.Should().Equal(7);
    }
}
