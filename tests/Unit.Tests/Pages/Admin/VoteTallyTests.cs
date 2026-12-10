using Api.Services;
using Common.Client;
using Common.Domain;
using Common.Domain.Request.Create;
using Common.Domain.Request.Update;
using Common.Enum;
using Common.Infrastructure.Persistence.Entities;
using Common.Local;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    public async Task GetVoteTally_Preview_Counts_Only_Answers_From_VoteValue_Questions()
    {
        using var db = TestUtils.CreateInMemoryDb(nameof(GetVoteTally_Preview_Counts_Only_Answers_From_VoteValue_Questions));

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
            [voteYes.Id, voteNo.Id, radioYes.Id, radioNo.Id],
            isPreview: true);

        result.IsSuccessStatusCode.Should().BeTrue();
        var tally = result.Value.Should().BeOfType<VoteTally>().Subject;
        tally.Yes.Should().Be(1);
        tally.No.Should().Be(1);
    }

    [Fact]
    public async Task GetVoteTally_NonPreview_Counts_From_Published_Snapshot()
    {
        using var db = TestUtils.CreateInMemoryDb(nameof(GetVoteTally_NonPreview_Counts_From_Published_Snapshot));

        var questionnaireId = Guid.NewGuid();
        var voteQuestionId = Guid.NewGuid();

        var voteYes = NewAnswer(questionnaireId, voteQuestionId, VoteValue.Yes);
        var voteNo = NewAnswer(questionnaireId, voteQuestionId, VoteValue.No);

        var snapshot = new QuestionnaireEntity
        {
            Id = questionnaireId,
            Title = "Q",
            CreatedBy = "test",
            Questions = new List<QuestionEntity>
            {
                new()
                {
                    Id = voteQuestionId, QuestionnaireId = questionnaireId, Order = 1, Content = "Vote",
                    Type = QuestionType.VoteValue, CreatedBy = "test", Answers = new List<AnswerEntity> { voteYes, voteNo }
                }
            }
        };

        var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter() }
        });

        db.Questionnaires.Add(new QuestionnaireEntity { Id = questionnaireId, Title = "Q", CreatedBy = "test" });
        db.QuestionnaireVersions.Add(new QuestionnaireVersionEntity
        {
            QuestionnaireId = questionnaireId, Version = 1, CreatedBy = "test", QuestionnaireJson = json
        });
        db.Questions.Add(new QuestionEntity
        {
            Id = voteQuestionId, QuestionnaireId = questionnaireId, Order = 1, Content = "Vote",
            Type = QuestionType.VoteValue, CreatedBy = "test"
        });

        voteYes.VoteValue = VoteValue.No;
        voteNo.IsDeleted = true;
        db.Answers.AddRange(voteYes, voteNo);
        await db.SaveChangesAsync();

        var service = new QuestionnaireRunnerService(db, new Moq.Mock<ILogger<QuestionnaireRunnerService>>().Object);

        var result = await service.GetVoteTally(questionnaireId, [voteYes.Id, voteNo.Id]);

        result.IsSuccessStatusCode.Should().BeTrue();
        var tally = result.Value.Should().BeOfType<VoteTally>().Subject;
        tally.Yes.Should().Be(1);
        tally.No.Should().Be(1);
    }

    [Fact]
    public async Task GetVoteTally_Returns_Zero_Counts_When_No_Voting_Answers_Exist()
    {
        using var db = TestUtils.CreateInMemoryDb(nameof(GetVoteTally_Returns_Zero_Counts_When_No_Voting_Answers_Exist));

        var questionnaireId = Guid.NewGuid();
        var radioQuestionId = Guid.NewGuid();

        db.Questionnaires.Add(new QuestionnaireEntity { Id = questionnaireId, Title = "Q", CreatedBy = "test" });
        db.Questions.Add(new QuestionEntity { Id = radioQuestionId, QuestionnaireId = questionnaireId, Order = 1, Content = "Radio", Type = QuestionType.SingleSelect, CreatedBy = "test" });
        var radioAnswer = NewAnswer(questionnaireId, radioQuestionId, VoteValue.Yes);
        db.Answers.Add(radioAnswer);
        await db.SaveChangesAsync();

        var service = new QuestionnaireRunnerService(db, new Moq.Mock<ILogger<QuestionnaireRunnerService>>().Object);

        var result = await service.GetVoteTally(questionnaireId, [radioAnswer.Id], isPreview: true);

        result.IsSuccessStatusCode.Should().BeTrue();
        var tally = result.Value.Should().BeOfType<VoteTally>().Subject;
        tally.Yes.Should().Be(0);
        tally.No.Should().Be(0);
    }

    [Fact]
    public async Task PublishQuestionnaire_Stores_VoteValue_And_NoResultContent_Changes_In_Versions()
    {
        using var db = TestUtils.CreateInMemoryDb(nameof(PublishQuestionnaire_Stores_VoteValue_And_NoResultContent_Changes_In_Versions));
        var questionnaireService = new QuestionnaireService(db, new Moq.Mock<ILogger<QuestionnaireService>>().Object);
        var contentService = new ContentService(db, new Moq.Mock<ILogger<ContentService>>().Object);
        var questionService = new QuestionService(db, new Moq.Mock<ILogger<QuestionService>>().Object);
        var answerService = new AnswerService(db, new Moq.Mock<ILogger<AnswerService>>().Object);

        var questionnaire = (await questionnaireService.CreateQuestionnaire(UserEmail, new CreateQuestionnaireRequestDto
        {
            Title = "Vote Publish Q"
        })).Value as QuestionnaireDto;
        questionnaire.Should().NotBeNull();

        var questionnaireEntity = await db.Questionnaires.FirstAsync(q => q.Id == questionnaire!.Id);
        questionnaireEntity.Slug = "vote-publish";
        questionnaireEntity.Contributors.Add("jane.doe@test.com");
        await db.SaveChangesAsync();

        var question = (await questionService.CreateQuestion(UserEmail, new CreateQuestionRequestDto
        {
            QuestionnaireId = questionnaire!.Id,
            Content = "Vote?",
            Type = QuestionType.VoteValue
        })).Value as QuestionDto;
        question.Should().NotBeNull();

        var answer = (await answerService.CreateAnswer(UserEmail, new CreateAnswerRequestDto
        {
            QuestionnaireId = questionnaire.Id,
            QuestionId = question!.Id,
            Content = "Yes",
            Priority = 1,
            VoteValue = VoteValue.Yes,
            DestinationType = DestinationType.ExternalLink,
            DestinationUrl = "https://www.gov.uk"
        })).Value as AnswerDto;
        answer.Should().NotBeNull();

        var content = (await contentService.CreateContent(UserEmail, new CreateContentRequestDto
        {
            QuestionnaireId = questionnaire.Id,
            Title = "Result",
            Content = "Yes result",
            NoResultContent = "No result v1"
        })).Value as ContentDto;
        content.Should().NotBeNull();

        var firstPublish = await questionnaireService.PublishQuestionnaire(UserEmail, questionnaire.Id);
        firstPublish.Type.Should().Be(ServiceResultType.NoContent);

        await answerService.UpdateAnswer(UserEmail, answer!.Id, new UpdateAnswerRequestDto
        {
            Content = "Yes",
            VoteValue = VoteValue.No,
            DestinationType = DestinationType.ExternalLink,
            DestinationUrl = "https://www.gov.uk"
        });
        await contentService.UpdateContent(UserEmail, content!.Id, new UpdateContentRequestDto
        {
            NoResultContent = "No result v2"
        });

        var secondPublish = await questionnaireService.PublishQuestionnaire(UserEmail, questionnaire.Id);
        secondPublish.Type.Should().Be(ServiceResultType.NoContent);

        var versionOne = await db.QuestionnaireVersions
            .FirstAsync(v => v.QuestionnaireId == questionnaire.Id && v.Version == 1);
        var versionTwo = await db.QuestionnaireVersions
            .FirstAsync(v => v.QuestionnaireId == questionnaire.Id && v.Version == 2);

        using (var doc1 = JsonDocument.Parse(versionOne.QuestionnaireJson))
        {
            var root1 = doc1.RootElement;
            root1.GetProperty("contents")[0].GetProperty("noResultContent").GetString().Should().Be("No result v1");
            root1.GetProperty("questions")[0].GetProperty("answers")[0].GetProperty("voteValue").GetString().Should().Be("Yes");
        }

        using (var doc2 = JsonDocument.Parse(versionTwo.QuestionnaireJson))
        {
            var root2 = doc2.RootElement;
            root2.GetProperty("contents")[0].GetProperty("noResultContent").GetString().Should().Be("No result v2");
            root2.GetProperty("questions")[0].GetProperty("answers")[0].GetProperty("voteValue").GetString().Should().Be("No");
        }
    }

    private const string UserEmail = "john.doe@test.com";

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
