using Api.Services;
using Common.Domain;
using Common.Enum;
using Common.Infrastructure.Persistence.Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Unit.Tests.Util;
using Xunit;

namespace Unit.Tests.Pages.Admin;

public class VoteTallyTests
{
    [Fact]
    public void GetResult_Returns_Yes_When_Yes_Count_Is_Greater_Than_No_Count()
    {
        var tally = new VoteTally { Yes = 3, No = 1 };

        VoteTally.GetResult(tally).Should().Be("Yes Result Message");
    }

    [Fact]
    public void GetResult_Returns_No_When_No_Count_Is_Greater_Than_Yes_Count()
    {
        var tally = new VoteTally { Yes = 1, No = 3 };

        VoteTally.GetResult(tally).Should().Be("No Result Message");
    }

    [Fact]
    public void GetResult_Returns_No_On_Tie()
    {
        var tally = new VoteTally { Yes = 2, No = 2 };

        VoteTally.GetResult(tally).Should().Be("No Result Message");
    }

    [Fact]
    public void GetResult_Returns_Null_When_Tally_Is_Null()
    {
        VoteTally.GetResult(null).Should().BeNull();
    }

    [Fact]
    public void GetResult_Returns_No_When_No_Votes_Cast()
    {
        var tally = new VoteTally { Yes = 0, No = 0 };

        VoteTally.GetResult(tally).Should().Be("No Result Message");
    }

    [Fact]
    public async Task GetVoteTally_Counts_Only_Answers_From_VoteValue_Questions()
    {
        using var db = TestUtils.CreateInMemoryDb(nameof(GetVoteTally_Counts_Only_Answers_From_VoteValue_Questions));

        var questionnaireId = Guid.NewGuid();
        var voteQuestionId = Guid.NewGuid();
        var radioQuestionId = Guid.NewGuid();

        db.Questionnaires.Add(new QuestionnaireEntity { Id = questionnaireId, Title = "Q", CreatedBy = "test" });
        db.Questions.AddRange(
            new QuestionEntity { Id = voteQuestionId, QuestionnaireId = questionnaireId, Order = 1, Content = "Vote", Type = QuestionType.VoteValue, CreatedBy = "test" },
            new QuestionEntity { Id = radioQuestionId, QuestionnaireId = questionnaireId, Order = 2, Content = "Radio", Type = QuestionType.SingleSelect, CreatedBy = "test" });

        var voteYes = NewAnswer(questionnaireId, voteQuestionId, VoteValue.Yes);
        var voteNo = NewAnswer(questionnaireId, voteQuestionId, VoteValue.No);
        var radioYes = NewAnswer(questionnaireId, radioQuestionId, VoteValue.Yes);
        var radioNo = NewAnswer(questionnaireId, radioQuestionId, VoteValue.No);
        db.Answers.AddRange(voteYes, voteNo, radioYes, radioNo);
        await db.SaveChangesAsync();

        var service = new QuestionnaireRunnerService(db, new Moq.Mock<ILogger<QuestionnaireRunnerService>>().Object);

        var result = await service.GetVoteTally(
            questionnaireId,
            [voteYes.Id, voteNo.Id, radioYes.Id, radioNo.Id]);

        result.IsSuccessStatusCode.Should().BeTrue();
        var tally = result.Value.Should().BeOfType<VoteTally>().Subject;
        tally.Yes.Should().Be(1);
        tally.No.Should().Be(1);
    }

    private static AnswerEntity NewAnswer(Guid questionnaireId, Guid questionId, VoteValue vote) => new()
    {
        Id = Guid.NewGuid(),
        QuestionnaireId = questionnaireId,
        QuestionId = questionId,
        Content = "Answer",
        VoteValue = vote,
        CreatedBy = "test"
    };
}
