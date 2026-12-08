using System.Text.Json;
using System.Text.Json.Serialization;
using Admin.Pages.Contents;
using Api.Services;
using Common.Client;
using Common.Domain;
using Common.Domain.Request.Create;
using Common.Domain.Request.Update;
using Common.Enum;
using Common.Local;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Unit.Tests.Util;
using Xunit;

namespace Unit.Tests.Pages.Admin;

public class ShowResultsSummaryTests
{
    private const string UserEmail = "john.doe@test.com";

    private readonly Mock<IApiClient> _mockApiClient = new();
    private readonly Mock<ILogger<EditContent>> _mockLogger = new();

    [Fact]
    public async Task OnPostSaveContent_ShowResultsSummaryToggle_Is_Sent_To_Api()
    {
        // Arrange
        var contentId = Guid.NewGuid();
        var pageModel = new EditContent(_mockApiClient.Object, _mockLogger.Object)
        {
            ContentId = contentId,
            QuestionnaireId = Guid.NewGuid(),
            ContentTitle = "Result",
            ContentValue = "Result content",
            ShowResultsSummary = true
        };

        // Act
        var result = await pageModel.OnPostSaveContentAsync();

        // Assert
        _mockApiClient.Verify(x => x.UpdateContentAsync(
            contentId,
            It.Is<UpdateContentRequestDto>(r => r.ShowResultsSummary == true)), Times.Once);
        result.Should().BeOfType<RedirectResult>();
    }

    [Fact]
    public async Task PublishQuestionnaire_Stores_ShowResultsSummary_Change_In_Version_ChangeLog()
    {
        // Arrange
        await using var db = TestUtils.CreateInMemoryDb(nameof(PublishQuestionnaire_Stores_ShowResultsSummary_Change_In_Version_ChangeLog));
        var questionnaireService = new QuestionnaireService(db, new Mock<ILogger<QuestionnaireService>>().Object);
        var contentService = new ContentService(db, new Mock<ILogger<ContentService>>().Object);
        var questionService = new QuestionService(db, new Mock<ILogger<QuestionService>>().Object);
        var answerService = new AnswerService(db, new Mock<ILogger<AnswerService>>().Object);

        var questionnaire = (await questionnaireService.CreateQuestionnaire(UserEmail, new CreateQuestionnaireRequestDto
        {
            Title = "Questionnaire"
        })).Value as QuestionnaireDto;
        questionnaire.Should().NotBeNull();

        var questionnaireEntity = await db.Questionnaires.FirstAsync(q => q.Id == questionnaire!.Id);
        questionnaireEntity.Slug = "show-results-summary";
        questionnaireEntity.Contributors.Add("jane.doe@test.com");
        await db.SaveChangesAsync();

        var content = (await contentService.CreateContent(UserEmail, new CreateContentRequestDto
        {
            QuestionnaireId = questionnaire!.Id,
            Title = "Result",
            Content = "Result content",
            ShowResultsSummary = false
        })).Value as ContentDto;
        content.Should().NotBeNull();

        var question = (await questionService.CreateQuestion(UserEmail, new CreateQuestionRequestDto
        {
            QuestionnaireId = questionnaire.Id,
            Content = "Question",
            Type = QuestionType.SingleSelect
        })).Value as QuestionDto;
        question.Should().NotBeNull();

        await answerService.CreateAnswer(UserEmail, new CreateAnswerRequestDto
        {
            QuestionnaireId = questionnaire.Id,
            QuestionId = question!.Id,
            Content = "Answer",
            Priority = 1,
            DestinationType = DestinationType.ExternalLink,
            DestinationUrl = "https://www.gov.uk"
        });

        var firstPublish = await questionnaireService.PublishQuestionnaire(UserEmail, questionnaire.Id);
        firstPublish.Type.Should().Be(ServiceResultType.NoContent);

        // Act
        await contentService.UpdateContent(UserEmail, content!.Id, new UpdateContentRequestDto
        {
            ShowResultsSummary = true
        });
        var secondPublish = await questionnaireService.PublishQuestionnaire(UserEmail, questionnaire.Id);
        secondPublish.Type.Should().Be(ServiceResultType.NoContent);

        // Assert
        var versionTwo = await db.QuestionnaireVersions
            .FirstAsync(v => v.QuestionnaireId == questionnaire.Id && v.Version == 2);

        versionTwo.ChangeLog.Should().NotBeNullOrEmpty();

        var changes = JsonSerializer.Deserialize<List<ChangeData>>(versionTwo.ChangeLog!, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        });

        changes.Should().NotBeNull();
        var showResultsSummaryChange = changes!.SingleOrDefault(c => c!.Path == "$.contents[0].showResultsSummary");
        showResultsSummaryChange.Should().NotBeNull();
        showResultsSummaryChange!.Kind.Should().Be(ChangeKind.Modified);
        showResultsSummaryChange.ThisValue!.ToString().Should().Be("false");
        showResultsSummaryChange.ThatValue!.ToString().Should().Be("true");
    }
}
