using System.Diagnostics;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Serialization;
using Api.Services;
using Common.Domain;
using Common.Domain.Frontend;
using Common.Enum;
using Common.Helpers;
using Common.Infrastructure.Persistence;
using Common.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Api.Services;

public interface IQuestionnaireRunnerService
{
    Task<ServiceResult> GetLastPublishedQuestionnaireInfo(string questionnaireIdOrSlug, bool isPreview = false);
    Task<ServiceResult> GetInitialQuestion(Guid questionnaireId, bool isPreview = false);
    Task<ServiceResult> GetCurrentQuestion(Guid questionnaireId, Guid questionId, bool isPreview = false);
    Task<ServiceResult> GetLastQuestion(Guid questionnaireId, bool isPreview = false);
    Task<ServiceResult> GetNextState(Guid questionnaireId, GetNextStateRequest request, bool isPreview = false);   
    Task<ServiceResult> GetVoteTally(Guid questionnaireId, List<Guid> answerIds, bool isPreview = false);
    Task<ServiceResult> GetPreviousState(Guid questionnaireId, int currentQuestionOrder, bool isPreview = false, string? answerHistory = null);
}

public class QuestionnaireRunnerService(GetToAnAnswerDbContext db, ILogger<QuestionnaireRunnerService> logger) : AbstractService, IQuestionnaireRunnerService
{
    public async Task<ServiceResult> GetLastPublishedQuestionnaireInfo(string questionnaireIdOrSlug, bool isPreview = false)
    {
        try
        {
            logger.LogInformation("GetLastPublishedQuestionnaireInfo started SlugOrId={Slug}", questionnaireIdOrSlug);

            QuestionnaireEntity? questionnaire; 

            if (isPreview && Guid.TryParse(questionnaireIdOrSlug, out var questionnaireId))
            {
                questionnaire = await db.Questionnaires.FirstOrDefaultAsync(q => q.Id == questionnaireId);
                
                if (questionnaire == null)
                    return NotFound(ProblemTrace("Failed to read questionnaire meta.", 404));
            }
            else
            {
                var questionnaireVersionJson =  await GetDraftOrLatestPublishedVersion(questionnaireSlug: questionnaireIdOrSlug);

                if (questionnaireVersionJson == null)
                    return NotFound(ProblemTrace("No published version found for this questionnaire.", 404));

                questionnaire = ToQuestionnaire(questionnaireVersionJson);
            
                if (questionnaire == null)
                    return NotFound(ProblemTrace("Failed to read questionnaire meta.", 404));

                logger.LogInformation("GetLastPublishedQuestionnaireInfo succeeded Slug={Slug} QuestionnaireId={QuestionnaireId}", questionnaireIdOrSlug, questionnaire.Id);
            }
            
            return Ok(new QuestionnaireInfoDto
            {
                Id = questionnaire.Id,
                DisplayTitle = questionnaire.DisplayTitle,
                Description = questionnaire.Description,
                Slug = questionnaire.Slug,
                HasStartPage = !string.IsNullOrWhiteSpace(questionnaire.DisplayTitle),
                
                TextColor = questionnaire.TextColor,
                BackgroundColor = questionnaire.BackgroundColor,
                PrimaryButtonColor = questionnaire.PrimaryButtonColor,
                SecondaryButtonColor = questionnaire.SecondaryButtonColor,
                StateColor = questionnaire.StateColor,
                ErrorMessageColor = questionnaire.ErrorMessageColor,
                DecorativeImage = questionnaire.DecorativeImage,
                ContinueButtonText = questionnaire.ContinueButtonText,
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetLastPublishedQuestionnaireInfo failed SlugOrId={Slug}", questionnaireIdOrSlug);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public async Task<ServiceResult> GetVoteTally(Guid questionnaireId, List<Guid> answerIds, bool isPreview = false)
    {
        try
        {
            logger.LogInformation("GetVoteTally started QuestionnaireId={QuestionnaireId} Preview={Preview}", questionnaireId, isPreview);

            List<VoteValue?> votes;

            if (isPreview)
            {
                votes = await db.Answers
                    .Where(a => a.QuestionnaireId == questionnaireId
                                && answerIds.Contains(a.Id)
                                && !a.IsDeleted
                                && a.VoteValue != null
                                && a.Question != null
                                && a.Question.Type == QuestionType.VoteValue)
                    .Select(a => a.VoteValue)
                    .ToListAsync();
            }
            else
            {
                var questionnaireVersionJson = await GetDraftOrLatestPublishedVersion(questionnaireId);
                var questionnaire = questionnaireVersionJson == null ? null : ToQuestionnaire(questionnaireVersionJson);

                votes = questionnaire?.Questions
                    .Where(q => !q.IsDeleted && q.Type == QuestionType.VoteValue)
                    .SelectMany(q => q.Answers)
                    .Where(a => !a.IsDeleted && a.VoteValue != null && answerIds.Contains(a.Id))
                    .Select(a => a.VoteValue)
                    .ToList() ?? new List<VoteValue?>();
            }

            return Ok(new VoteTally
            {
                Yes = votes.Count(v => v == VoteValue.Yes),
                No = votes.Count(v => v == VoteValue.No)
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetVoteTally failed QuestionnaireId={QuestionnaireId}", questionnaireId);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public async Task<ServiceResult> GetInitialQuestion(Guid questionnaireId, bool isPreview = false)
    {
        try
        {
            logger.LogInformation("GetInitialQuestion started QuestionnaireId={QuestionnaireId}", questionnaireId);

            var isExisting = await db.Questionnaires.AnyAsync(q => q.Id == questionnaireId);
            
            if (!isExisting)
                return NotFound(ProblemTrace("The questionnaire does not exist.", 404));
            
            QuestionEntity? initialQuestion;
            
            if (isPreview)
            {
                initialQuestion = await db.Questions
                    .Include(x => x.Answers.Where(a => !a.IsDeleted))
                    .FirstOrDefaultAsync(x => x.QuestionnaireId == questionnaireId && x.Order == 1 && 
                                              !x.IsDeleted);
            }
            else
            {
                var questionnaireVersionJson = await GetDraftOrLatestPublishedVersion(questionnaireId);

                if (questionnaireVersionJson == null)
                    return BadRequest(ProblemTrace("No published version found for this questionnaire.", 400));
                
                var questionnaire = ToQuestionnaire(questionnaireVersionJson);

                initialQuestion = questionnaire?.Questions.FirstOrDefault(q => q is { Order: 1, IsDeleted: false });
            }

            if (initialQuestion == null)
                return BadRequest(ProblemTrace("The questionnaire does not have a starting question.", 400));

            logger.LogInformation("GetInitialQuestion succeeded QuestionnaireId={QuestionnaireId} QuestionId={QuestionId}", questionnaireId, initialQuestion.Id);
            return Ok(new QuestionDto
            {
                Id = initialQuestion.Id,
                QuestionnaireId = initialQuestion.QuestionnaireId,
                Content = initialQuestion.Content,
                Description = initialQuestion.Description,
                Order = initialQuestion.Order,
                Answers = initialQuestion.Answers.Select(a => new AnswerDto
                {
                    Id = a.Id,
                    Content = a.Content,
                    Description = a.Description,
                    QuestionId = a.QuestionId,
                    Priority = a.Priority
                }).ToList(),
                Type = initialQuestion.Type,
                ReferenceName = initialQuestion.ReferenceName
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetInitialQuestion failed QuestionnaireId={QuestionnaireId}", questionnaireId);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public async Task<ServiceResult> GetCurrentQuestion(Guid questionnaireId, Guid questionId, bool isPreview = false)
    {
        try
        {
            logger.LogInformation("GetCurrentQuestion started QuestionnaireId={QuestionnaireId}, QuestionId={QuestionId}", questionnaireId, questionId);

            var isExisting = await db.Questionnaires.AnyAsync(q => q.Id == questionnaireId);
            
            if (!isExisting)
                return NotFound(ProblemTrace("The questionnaire does not exist.", 404));
            
            QuestionEntity? currentQuestion;
            
            if (isPreview)
            {
                currentQuestion = await db.Questions
                    .Include(x => x.Answers.Where(a => !a.IsDeleted))
                    .FirstOrDefaultAsync(x => x.QuestionnaireId == questionnaireId && x.Id == questionId && 
                                              !x.IsDeleted);
            }
            else
            {
                var questionnaireVersionJson = await GetDraftOrLatestPublishedVersion(questionnaireId);

                if (questionnaireVersionJson == null)
                    return BadRequest(ProblemTrace("No published version found for this questionnaire.", 400));
                
                var questionnaire = ToQuestionnaire(questionnaireVersionJson);

                currentQuestion = questionnaire?.Questions.FirstOrDefault(q => q is { IsDeleted: false } && q.Id == questionId);
            }

            if (currentQuestion == null)
                return NotFound(ProblemTrace("The question provided cannot be found within the questionnaire provided.", 404));

            logger.LogInformation("GetCurrentQuestion succeeded QuestionnaireId={QuestionnaireId} QuestionId={QuestionId}", questionnaireId, currentQuestion.Id);
            return Ok(new QuestionDto
            {
                Id = currentQuestion.Id,
                QuestionnaireId = currentQuestion.QuestionnaireId,
                Content = currentQuestion.Content,
                Description = currentQuestion.Description,
                Order = currentQuestion.Order,
                Answers = currentQuestion.Answers.Select(a => new AnswerDto
                {
                    Id = a.Id,
                    Content = a.Content,
                    Description = a.Description,
                    QuestionId = a.QuestionId,
                    Priority = a.Priority
                }).ToList(),
                Type = currentQuestion.Type,
                ReferenceName = currentQuestion.ReferenceName
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetCurrentQuestion failed QuestionnaireId={QuestionnaireId}, QuestionId={QuestionId}", questionnaireId, questionId);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public async Task<ServiceResult> GetLastQuestion(Guid questionnaireId, bool isPreview = false)
    {
        try
        {
            logger.LogInformation("GetLastQuestion started QuestionnaireId={QuestionnaireId}", questionnaireId);

            var isExisting = await db.Questionnaires.AnyAsync(q => q.Id == questionnaireId);

            if (!isExisting)
                return NotFound(ProblemTrace("The questionnaire does not exist.", 404));

            QuestionEntity? lastQuestion;

            if (isPreview)
            {
                lastQuestion = await db.Questions
                    .Include(x => x.Answers.Where(a => !a.IsDeleted))
                    .Where(x => x.QuestionnaireId == questionnaireId && !x.IsDeleted)
                    .OrderByDescending(x => x.Order)
                    .FirstOrDefaultAsync();
            }
            else
            {
                var questionnaireVersionJson = await GetDraftOrLatestPublishedVersion(questionnaireId);

                if (questionnaireVersionJson == null)
                    return BadRequest(ProblemTrace("No published version found for this questionnaire.", 400));

                var questionnaire = ToQuestionnaire(questionnaireVersionJson);

                lastQuestion = questionnaire?.Questions
                    .Where(q => !q.IsDeleted)
                    .OrderByDescending(q => q.Order)
                    .FirstOrDefault();
            }

            if (lastQuestion == null)
                return NotFound(ProblemTrace("No questions found in the questionnaire.", 404));

            logger.LogInformation("GetLastQuestion succeeded QuestionnaireId={QuestionnaireId} QuestionId={QuestionId}", questionnaireId, lastQuestion.Id);
            return Ok(new QuestionDto
            {
                Id = lastQuestion.Id,
                QuestionnaireId = lastQuestion.QuestionnaireId,
                Content = lastQuestion.Content,
                Description = lastQuestion.Description,
                Order = lastQuestion.Order,
                Answers = lastQuestion.Answers.Select(a => new AnswerDto
                {
                    Id = a.Id,
                    Content = a.Content,
                    Description = a.Description,
                    QuestionId = a.QuestionId,
                    Priority = a.Priority
                }).ToList(),
                Type = lastQuestion.Type,
                ReferenceName = lastQuestion.ReferenceName
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetLastQuestion failed QuestionnaireId={QuestionnaireId}", questionnaireId);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public async Task<ServiceResult> GetNextState(Guid questionnaireId, GetNextStateRequest request, bool isPreview = false)
    {
        try
        {
            logger.LogInformation("GetNextState started QuestionnaireId={QuestionnaireId}", questionnaireId);

            var isExisting = await db.Questionnaires.AnyAsync(q => q.Id == questionnaireId);
            
            if (!isExisting)
                return NotFound(ProblemTrace("The questionnaire does not exist.", 404));
            
            if (request.SelectedAnswerIds.Count == 0)
            {
                return BadRequest(ProblemTrace("No answer was selected.", 400));           
            }

            var selectedAnswerId =
                await db.Answers.Where(x => request.SelectedAnswerIds.Contains(x.Id))
                    .OrderBy(x => Math.Abs(x.Priority) < 0.00001f ? float.MaxValue : x.Priority)
                    .Select(x => x.Id)
                    .FirstAsync();

            QuestionnaireEntity? questionnaire = null;
            AnswerEntity? answer;

            if (isPreview)
            {
                answer = await db.Answers.FirstOrDefaultAsync(x => x.Id == selectedAnswerId);
            }
            else
            {
                var questionnaireVersionJson = await GetDraftOrLatestPublishedVersion(questionnaireId);
                
                if (questionnaireVersionJson == null)
                    return BadRequest(ProblemTrace("No published version found for this questionnaire.", 400));
                
                questionnaire = ToQuestionnaire(questionnaireVersionJson);
                
                answer = questionnaire?.Questions.SelectMany(q => q.Answers).FirstOrDefault(a => a.Id == selectedAnswerId);
            }

            if (answer == null)
                return BadRequest(ProblemTrace("The selected answer was not found.", 400));
            
            switch (answer.DestinationType)
            {
                case null:
                    return await GetDestinationQuestion(x => 
                        x.QuestionnaireId == questionnaireId && 
                        x.Order == request.CurrentQuestionOrder+1 && !x.IsDeleted, isPreview, questionnaire?.Questions);
                case DestinationType.CustomContent:
                    return await GetDestinationContent(x =>
                        x.Id == answer.DestinationContentId && !x.IsDeleted, isPreview, questionnaire?.Contents);
                case DestinationType.InterimThenQuestion:
                    return await GetDestinationContentAndQuestion(x =>
                            x.Id == answer.DestinationQuestionId && !x.IsDeleted, x =>
                            x.Id == answer.DestinationContentId && !x.IsDeleted, isPreview, questionnaire?.Questions,
                        questionnaire?.Contents);
                case DestinationType.Question:
                    return await GetDestinationQuestion(x =>
                        x.Id == answer.DestinationQuestionId && !x.IsDeleted, isPreview, questionnaire?.Questions);
                default:
                    logger.LogInformation("GetNextState resolved to external destination for AnswerId={AnswerId}", selectedAnswerId);
                    return Ok(new DestinationDto
                    {
                        Type = answer.DestinationType,
                        Content = answer.DestinationUrl
                    });
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetNextState failed QuestionnaireId={QuestionnaireId}", questionnaireId);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    [ApiExplorerSettings(IgnoreApi = true)]
    private async Task<ServiceResult> GetDestinationQuestion(Expression<Func<QuestionEntity,bool>> destination, bool isPreview = false, ICollection<QuestionEntity>? questions = null)
    {
        try
        {
            QuestionEntity? questionEntity = null;

            if (isPreview)
            {
                questionEntity = await db.Questions.Where(destination)
                    .Include(x => x.Answers.Where(a => !a.IsDeleted))
                    .FirstOrDefaultAsync();
                
            }
            else if (questions is { Count: > 0 })
            {
                questionEntity = questions.FirstOrDefault(destination.Compile());
            }

            if (questionEntity == null)
                return BadRequest(ProblemTrace("Next question could not be determined.", 400));

            return Ok(ToDestinationDto(questionEntity));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetDestinationQuestion failed");
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }
    
    [ApiExplorerSettings(IgnoreApi = true)]
    private async Task<ServiceResult> GetDestinationContentAndQuestion(Expression<Func<QuestionEntity,bool>> destination, Expression<Func<ContentEntity, bool>> content, bool isPreview = false, ICollection<QuestionEntity>? questions = null, ICollection<ContentEntity>? contents = null)
    {
        try
        {
            QuestionEntity? questionEntity = null;

            if (isPreview)
            {
                questionEntity = await db.Questions.Where(destination)
                    .Include(x => x.Answers.Where(a => !a.IsDeleted))
                    .FirstOrDefaultAsync();
                
            }
            else if (questions is { Count: > 0 })
            {
                questionEntity = questions.FirstOrDefault(destination.Compile());
            }

            if (questionEntity == null)
                return BadRequest(ProblemTrace("Next question could not be determined.", 400));

            ContentEntity? contentEntity = null;

            if (isPreview)
            {
                contentEntity = await db.Contents.FirstOrDefaultAsync(content);
            }
            else if (contents is { Count: > 0 })
            {
                contentEntity = contents.FirstOrDefault(content.Compile());

            }
        
            if (contentEntity == null)
                return BadRequest();

            return Ok(new DestinationDto
            {
                Type = DestinationType.InterimThenQuestion,
                Content = contentEntity.Content,
                SecondaryContent = contentEntity.SecondaryContent,
                NoResultContent = contentEntity.NoResultContent,
                Title = contentEntity.Title,
                Question = ToDestinationDto(questionEntity)?.Question,
                ReferenceName = contentEntity.ReferenceName
            });
            
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetDestinationQuestion failed");
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    private DestinationDto? ToDestinationDto(QuestionEntity questionEntity)
    {
        return new DestinationDto
        {
            Type = DestinationType.Question,
            Question = new QuestionDto
            {
                Id = questionEntity.Id,
                Content = questionEntity.Content,
                Description = questionEntity.Description,
                Order = questionEntity.Order,
                Answers = questionEntity.Answers.Select(a => new AnswerDto
                {
                    Id = a.Id,
                    Content = a.Content,
                    Description = a.Description,
                    QuestionId = a.QuestionId,
                    Priority = a.Priority,
                }).ToList(),
                Type = questionEntity.Type,
                ReferenceName = questionEntity.ReferenceName
            }
        };
    }
    
    private async Task<ServiceResult> GetDestinationContent(Expression<Func<ContentEntity, bool>> destination, bool isPreview = false, ICollection<ContentEntity>? contents = null)
    {
        ContentEntity? contentEntity = null;

        if (isPreview)
        {
            contentEntity = await db.Contents.FirstOrDefaultAsync(destination);
        }
        else if (contents is { Count: > 0 })
        {
            contentEntity = contents.FirstOrDefault(destination.Compile());

        }
        
        if (contentEntity == null)
            return BadRequest();

        return Ok(new DestinationDto
        {
            Type = DestinationType.CustomContent,
            Content = contentEntity.Content,
            SecondaryContent = contentEntity.SecondaryContent,
            NoResultContent = contentEntity.NoResultContent,            
            Title = contentEntity.Title,
            ReferenceName = contentEntity.ReferenceName,
            ShowResultsSummary = contentEntity.ShowResultsSummary
        });
    }

    private async Task<string?> GetDraftOrLatestPublishedVersion(Guid? questionnaireId = null, string? questionnaireSlug = null)
    {
        var questionnaireVersionJson =  await db.QuestionnaireVersions
            .Where(qv => db.Questionnaires
                .Any(q => (q.Id == qv.QuestionnaireId && (questionnaireId == null || q.Id == questionnaireId)) &&
                          (questionnaireSlug == null || q.Slug == questionnaireSlug) &&
                          q.Status != EntityStatus.Deleted && !q.IsUnpublished))
            .OrderByDescending(qv => qv.Version)
            .Select(qv => qv.QuestionnaireJson)
            .FirstOrDefaultAsync();
        
        return questionnaireVersionJson;
    }

    private QuestionnaireEntity? ToQuestionnaire(string questionnaireJson)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));

        return JsonSerializer.Deserialize<QuestionnaireEntity>(questionnaireJson, options);
    }

    public async Task<ServiceResult> GetPreviousState(Guid questionnaireId, int currentQuestionOrder, bool isPreview = false, string? answerHistory = null)
    {
        try
        {
            logger.LogInformation("GetPreviousState started QuestionnaireId={QuestionnaireId} CurrentOrder={CurrentOrder}", questionnaireId, currentQuestionOrder);

            var isExisting = await db.Questionnaires.AnyAsync(q => q.Id == questionnaireId);

            if (!isExisting)
                return NotFound(ProblemTrace("The questionnaire does not exist.", 404));

            // If we're at the first question (Order 1), there's no previous question
            if (currentQuestionOrder <= 1)
                return BadRequest(ProblemTrace("Cannot go back from the first question.", 400));

            List<QuestionEntity> questions;

            if (isPreview)
            {
                questions = await db.Questions
                    .Include(x => x.Answers.Where(a => !a.IsDeleted))
                    .Where(x => x.QuestionnaireId == questionnaireId && !x.IsDeleted)
                    .ToListAsync();
            }
            else
            {
                var questionnaireVersionJson = await GetDraftOrLatestPublishedVersion(questionnaireId);

                if (questionnaireVersionJson == null)
                    return BadRequest(ProblemTrace("No published version found for this questionnaire.", 400));

                var questionnaire = ToQuestionnaire(questionnaireVersionJson);

                questions = questionnaire?.Questions.Where(q => q is { Order: > 0, IsDeleted: false }).ToList() ?? [];
            }

            var previousQuestion = ResolvePreviousQuestion(questions, currentQuestionOrder, answerHistory);

            if (previousQuestion == null)
                return BadRequest(ProblemTrace("Previous question could not be determined.", 400));

            logger.LogInformation("GetPreviousState succeeded QuestionnaireId={QuestionnaireId} QuestionId={QuestionId}", questionnaireId, previousQuestion.Id);
            return Ok(ToDestinationDto(previousQuestion));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetPreviousState failed QuestionnaireId={QuestionnaireId}", questionnaireId);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    private static QuestionEntity? ResolvePreviousQuestion(List<QuestionEntity> questions, int currentQuestionOrder, string? answerHistory)
    {
        var currentQuestion = questions.FirstOrDefault(q => q.Order == currentQuestionOrder);

        if (currentQuestion != null)
        {
            // History is the actual path taken (stale branches are sliced off when a question is re-answered),
            // so the previous question is the entry immediately before the current one.
            var answeredIds = AnswerHistoryHelper.GetAnsweredQuestionIds(answerHistory);
            var currentIndex = answeredIds.IndexOf(currentQuestion.Id);
            var path = currentIndex >= 0 ? answeredIds.Take(currentIndex) : answeredIds;

            var previous = path
                .Select(id => questions.FirstOrDefault(q => q.Id == id))
                .OfType<QuestionEntity>()
                .LastOrDefault();

            if (previous != null)
                return previous;
        }

        return questions.FirstOrDefault(q => q.Order == currentQuestionOrder - 1);
    }
}