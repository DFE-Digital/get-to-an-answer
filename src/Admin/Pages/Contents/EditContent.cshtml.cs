using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Common.Client;
using Common.Domain;
using Common.Domain.Request.Update;
using Common.Enum;
using Common.Models;
using Common.Models.PageModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;

namespace Admin.Pages.Contents;

[Authorize]
public class EditContent(IApiClient apiClient, ILogger<EditContent> logger) : BasePageModel
{
    [FromRoute(Name = "questionnaireId")] public Guid QuestionnaireId { get; set; }
    [FromRoute(Name = "contentId")] public Guid ContentId { get; set; }

    [Required(ErrorMessage = "Enter a title to save")]
    [BindProperty] public string ContentTitle { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter text for the main content to save")]
    [BindProperty] public string ContentValue { get; set; } = string.Empty;

    [MaxLength(10000, ErrorMessage = "Secondary content must be 10000 characters or fewer")]
    [BindProperty] public string? SecondaryContentValue { get; set; }

    [MaxLength(10000, ErrorMessage = "No result content must be 10000 characters or fewer")]
    [BindProperty] public string? NoResultContentValue { get; set; }

    [BindProperty] public string? ContentRefName { get; set; }

    [BindProperty] public bool ShowResultsSummary { get; set; }

    public bool HasVoteValueQuestion { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        BackLinkSlug = string.Format(Routes.AddAndEditResultPages, QuestionnaireId);

        try
        {
            var content = await GetContent();

            if (content == null)
            {
                logger.LogWarning("Content {ContentId} not found", ContentId);
                throw new Exception($"Content {ContentId} not found");
            }

            PopulateFields(content);
            await LoadHasVoteValueQuestionAsync();
        }
        catch (Exception e)
        {
            logger.LogError(e, e.Message);
            return RedirectToErrorPage();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSaveContentAsync()
    {
        try
        {
            if (!ModelState.IsValid)
            {
                await LoadHasVoteValueQuestionAsync();
                return Page();
            }

            await apiClient.UpdateContentAsync(ContentId, new UpdateContentRequestDto
            {
                Title = ContentTitle,
                Content = ContentValue,
                SecondaryContent = SecondaryContentValue,
                ClearSecondaryContent = string.IsNullOrEmpty(SecondaryContentValue),
                NoResultContent = NoResultContentValue,
                ClearNoResultContent = HttpContext?.Request.HasFormContentType == true
                    && Request.Form.ContainsKey(nameof(NoResultContentValue))
                    && string.IsNullOrEmpty(NoResultContentValue),
                ReferenceName = ContentRefName,
                ShowResultsSummary = ShowResultsSummary
            });

            TempData[nameof(QuestionnaireState)] = JsonConvert.SerializeObject(new QuestionnaireState { JustUpdatedResultsPage = true, ResultsPageTitle = ContentTitle });

            return Redirect(string.Format(Routes.AddAndEditResultPages, QuestionnaireId));
        }
        catch (Exception e)
        {
            logger.LogError(e, e.Message);
            return RedirectToErrorPage();
        }
    }

    public IActionResult OnPostDeleteContent()
    {
        TempData["ContentReferenceName"] = ContentRefName;
        TempData["ContentTitle"] = ContentTitle;

        return Redirect(string.Format(Routes.ConfirmDeleteContent, QuestionnaireId, ContentId));
    }

    private async Task<ContentDto?> GetContent() => await apiClient.GetContentAsync(ContentId);

    private async Task LoadHasVoteValueQuestionAsync()
    {
        var questions = await apiClient.GetQuestionsAsync(QuestionnaireId);
        HasVoteValueQuestion = questions.Any(q => q.Type == QuestionType.VoteValue);
    }

    private void PopulateFields(ContentDto content)
    {
        ContentTitle = content.Title;
        ContentValue = content.Content;
        SecondaryContentValue = content.SecondaryContent;
        NoResultContentValue = content.NoResultContent;
        ContentRefName = content.ReferenceName!;
        ShowResultsSummary = content.ShowResultsSummary;
    }
}