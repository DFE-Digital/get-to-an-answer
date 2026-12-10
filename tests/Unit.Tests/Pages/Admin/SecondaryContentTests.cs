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
using Common.Versioning;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Unit.Tests.Util;
using Xunit;

namespace Unit.Tests.Pages.Admin;

public class SecondaryContentTests
{
    private const string UserEmail = "john.doe@test.com";

    private readonly Mock<IApiClient> _mockApiClient = new();
    private readonly Mock<ILogger<EditContent>> _mockEditLogger = new();
    private readonly Mock<ILogger<AddContent>> _mockAddLogger = new();

    [Fact]
    public async Task OnPostSaveContent_SecondaryContent_Is_Sent_To_Api()
    {
        // Arrange
        var contentId = Guid.NewGuid();
        var pageModel = new EditContent(_mockApiClient.Object, _mockEditLogger.Object)
        {
            ContentId = contentId,
            QuestionnaireId = Guid.NewGuid(),
            ContentTitle = "Result",
            ContentValue = "Result content",
            SecondaryContentValue = "Secondary content"
        };

        // Act
        var result = await pageModel.OnPostSaveContentAsync();

        // Assert
        _mockApiClient.Verify(x => x.UpdateContentAsync(
            contentId,
            It.Is<UpdateContentRequestDto>(r => r.SecondaryContent == "Secondary content" && !r.ClearSecondaryContent)), Times.Once);
        result.Should().BeOfType<RedirectResult>();
    }

    [Fact]
    public async Task OnPostSaveContent_SecondaryContent_Null_Is_Sent_To_Api()
    {
        // Arrange
        var contentId = Guid.NewGuid();
        var pageModel = new EditContent(_mockApiClient.Object, _mockEditLogger.Object)
        {
            ContentId = contentId,
            QuestionnaireId = Guid.NewGuid(),
            ContentTitle = "Result",
            ContentValue = "Result content",
            SecondaryContentValue = null
        };

        // Act
        await pageModel.OnPostSaveContentAsync();

        // Assert
        _mockApiClient.Verify(x => x.UpdateContentAsync(
            contentId,
            It.Is<UpdateContentRequestDto>(r => r.SecondaryContent == null && r.ClearSecondaryContent)), Times.Once);
    }

    [Fact]
    public async Task OnPostSaveContent_SecondaryContent_Empty_Clears_Secondary_Content()
    {
        // Arrange
        var contentId = Guid.NewGuid();
        var pageModel = new EditContent(_mockApiClient.Object, _mockEditLogger.Object)
        {
            ContentId = contentId,
            QuestionnaireId = Guid.NewGuid(),
            ContentTitle = "Result",
            ContentValue = "Result content",
            SecondaryContentValue = string.Empty
        };

        // Act
        await pageModel.OnPostSaveContentAsync();

        // Assert
        _mockApiClient.Verify(x => x.UpdateContentAsync(
            contentId,
            It.Is<UpdateContentRequestDto>(r => r.ClearSecondaryContent)), Times.Once);
    }

    [Fact]
    public async Task OnGetAsync_Populates_SecondaryContentValue_From_Api()
    {
        // Arrange
        var contentId = Guid.NewGuid();
        _mockApiClient.Setup(x => x.GetContentAsync(contentId))
            .ReturnsAsync(new ContentDto
            {
                Title = "Result",
                Content = "Result content",
                SecondaryContent = "Secondary content",
                ReferenceName = "ref"
            });

        _mockApiClient.Setup(x => x.GetQuestionsAsync(It.IsAny<Guid>()))
            .ReturnsAsync(new List<QuestionDto>());

        var pageModel = new EditContent(_mockApiClient.Object, _mockEditLogger.Object)
        {
            ContentId = contentId,
            QuestionnaireId = Guid.NewGuid()
        };

        // Act
        var result = await pageModel.OnGetAsync();

        // Assert
        pageModel.SecondaryContentValue.Should().Be("Secondary content");
        result.Should().BeOfType<PageResult>();
    }

    [Fact]
    public async Task OnPost_SecondaryContent_Is_Sent_To_Api_On_Create()
    {
        // Arrange
        var questionnaireId = Guid.NewGuid();
        var pageModel = new AddContent(_mockAddLogger.Object, _mockApiClient.Object)
        {
            QuestionnaireId = questionnaireId,
            ContentTitle = "Result",
            ContentValue = "Result content",
            SecondaryContentValue = "Secondary content"
        };

        // Act
        var result = await pageModel.OnPost();

        // Assert
        _mockApiClient.Verify(x => x.CreateContentAsync(
            It.Is<CreateContentRequestDto>(r =>
                r.QuestionnaireId == questionnaireId &&
                r.SecondaryContent == "Secondary content")), Times.Once);
        result.Should().BeOfType<RedirectResult>();
    }

    [Fact]
    public void RenderCompare_SecondaryContent_Change_Is_Recorded()
    {
        var oldJson = """{"contents":[{"title":"Result","content":"Main","secondaryContent":"Original secondary"}]}""";
        var newJson = """{"contents":[{"title":"Result","content":"Main","secondaryContent":"Updated secondary"}]}""";

        var changeMap = VersionDiffRenderer.RenderCompare(oldJson, newJson);

        changeMap.Should().NotBeNull();
        changeMap.Should().ContainKey("$.contents[0].secondaryContent");
        var change = changeMap!["$.contents[0].secondaryContent"];
        change!.Kind.Should().Be(ChangeKind.Modified);
        change.ThisValue!.ToString().Should().Be("Original secondary");
        change.ThatValue!.ToString().Should().Be("Updated secondary");
    }

    [Fact]
    public void RenderCompare_Unchanged_SecondaryContent_Is_Not_Recorded()
    {
        var json = """{"contents":[{"title":"Result","content":"Main","secondaryContent":"Same"}]}""";

        var changeMap = VersionDiffRenderer.RenderCompare(json, json);

        changeMap.Should().NotBeNull();
        changeMap.Should().NotContainKey("$.contents[0].secondaryContent");
    }

    [Fact]
    public async Task CloneQuestionnaire_Copies_SecondaryContent_To_Cloned_Content()
    {
        // Arrange
        await using var db = TestUtils.CreateInMemoryDb(nameof(CloneQuestionnaire_Copies_SecondaryContent_To_Cloned_Content));
        var questionnaireService = new QuestionnaireService(db, new Mock<ILogger<QuestionnaireService>>().Object);
        var contentService = new ContentService(db, new Mock<ILogger<ContentService>>().Object);

        var questionnaire = (await questionnaireService.CreateQuestionnaire(UserEmail, new CreateQuestionnaireRequestDto
        {
            Title = "Original"
        })).Value as QuestionnaireDto;
        questionnaire.Should().NotBeNull();

        await contentService.CreateContent(UserEmail, new CreateContentRequestDto
        {
            QuestionnaireId = questionnaire!.Id,
            Title = "Result",
            Content = "Result content",
            SecondaryContent = "Secondary content"
        });

        // Act
        await questionnaireService.CloneQuestionnaire(UserEmail, questionnaire.Id, new CloneQuestionnaireRequestDto
        {
            OriginalQuestionnaireId = questionnaire.Id,
            Title = "Clone"
        });

        // Assert
        var cloneId = db.Questionnaires.Single(q => q.Id != questionnaire.Id).Id;
        var clonedContent = db.Contents.Single(c => c.QuestionnaireId == cloneId);
        clonedContent.SecondaryContent.Should().Be("Secondary content");
    }

    [Fact]
    public async Task PublishQuestionnaire_Stores_SecondaryContent_Change_In_Version_ChangeLog()
    {
        // Arrange
        await using var db = TestUtils.CreateInMemoryDb(nameof(PublishQuestionnaire_Stores_SecondaryContent_Change_In_Version_ChangeLog));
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
        questionnaireEntity.Slug = "secondary-content";
        questionnaireEntity.Contributors.Add("jane.doe@test.com");
        await db.SaveChangesAsync();

        var content = (await contentService.CreateContent(UserEmail, new CreateContentRequestDto
        {
            QuestionnaireId = questionnaire!.Id,
            Title = "Result",
            Content = "Result content",
            SecondaryContent = "Original secondary"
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
        var updateResult = await contentService.UpdateContent(UserEmail, content!.Id, new UpdateContentRequestDto
        {
            SecondaryContent = "Updated secondary"
        });
        updateResult.Type.Should().Be(ServiceResultType.NoContent);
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
        var secondaryContentChange = changes!.SingleOrDefault(c => c!.Path == "$.contents[0].secondaryContent");
        secondaryContentChange.Should().NotBeNull();
        secondaryContentChange!.Kind.Should().Be(ChangeKind.Modified);
        secondaryContentChange.ThisValue!.ToString().Should().Be("Original secondary");
        secondaryContentChange.ThatValue!.ToString().Should().Be("Updated secondary");
    }
}
