using Admin.Pages.Contents;
using Common.Client;
using Common.Domain;
using Common.Domain.Request.Create;
using Common.Domain.Request.Update;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Unit.Tests.Pages.Admin;

public class SecondaryContentTests
{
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
            It.Is<UpdateContentRequestDto>(r => r.SecondaryContent == "Secondary content")), Times.Once);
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
            It.Is<UpdateContentRequestDto>(r => r.SecondaryContent == null)), Times.Once);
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
}
