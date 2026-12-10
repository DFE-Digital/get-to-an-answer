using System.ComponentModel.DataAnnotations;
using Common.Client;
using Common.Domain.Request.Create;
using Common.Enum;
using Common.Models;
using Common.Models.PageModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;

namespace Admin.Pages.Contents;

[Authorize]
public class AddContent(ILogger<AddContent> logger, IApiClient apiClient) : BasePageModel
{
    [FromRoute(Name = "questionnaireId")] public Guid QuestionnaireId { get; set; }

    [BindProperty] 
    [Required(ErrorMessage = "Enter a title to save")] 
    public string ContentTitle { get; set; } = "";

    [BindProperty] 
    [Required(ErrorMessage = "Enter text for the main content to save")] 
    public string ContentValue { get; set; } = "";

    [BindProperty]
    [MaxLength(10000, ErrorMessage = "No result content must be 10000 characters or fewer")]
    public string? NoResultContentValue { get; set; }

    [BindProperty]
    [MaxLength(10000, ErrorMessage = "Secondary content must be 10000 characters or fewer")]
    public string? SecondaryContentValue { get; set; }

    [BindProperty] 
    public string? ContentRefName { get; set; } = "";

    [BindProperty] 
    public bool ShowResultsSummary { get; set; }

    public bool HasVoteValueQuestion { get; set; }

    public async Task<IActionResult> OnGet()
    {
        BackLinkSlug = string.Format(Routes.AddAndEditResultPages, QuestionnaireId);
        await LoadHasVoteValueQuestionAsync();

        return Page();
    }

    public async Task<IActionResult> OnPost()
    {
        if (!ModelState.IsValid)
        {
            await LoadHasVoteValueQuestionAsync();
            return Page();
        }

        try
        {
            await apiClient.CreateContentAsync(new CreateContentRequestDto
            {
                QuestionnaireId = QuestionnaireId,
                Title = ContentTitle,
                Content = ContentValue,
                SecondaryContent = SecondaryContentValue,
                NoResultContent = NoResultContentValue,                
                ReferenceName = ContentRefName,
                ShowResultsSummary = ShowResultsSummary
            });
            
            TempData[nameof(QuestionnaireState)] = JsonConvert.SerializeObject(new QuestionnaireState { JustAddedResultsPage = true, ResultsPageTitle = ContentTitle });

            return Redirect(string.Format(Routes.AddAndEditResultPages, QuestionnaireId));
        }
        catch (Exception e)
        {
            logger.LogError(e, "Error creating content for questionnaire {QuestionnaireId}", QuestionnaireId);
            return RedirectToErrorPage();
        }
    }

    private async Task LoadHasVoteValueQuestionAsync()
    {
        var questions = await apiClient.GetQuestionsAsync(QuestionnaireId);
        HasVoteValueQuestion = questions.Any(q => q.Type == QuestionType.VoteValue);
    }
}