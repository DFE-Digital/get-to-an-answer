using System.Diagnostics;
using Common.Domain;
using Common.Domain.Request.Create;
using Common.Domain.Request.Update;
using Common.Enum;
using Common.Infrastructure.Persistence;
using Common.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public interface IAnswerService
{
    Task<ServiceResult> CreateAnswer(string userId, CreateAnswerRequestDto request, Action<AnswerEntity>? preSaveAction = null);
    ServiceResult GetAnswer(string userId, Guid id);
    ServiceResult GetAnswers(string userId, Guid questionId);
    Task<ServiceResult> UpdateAnswer(string userId, Guid id, UpdateAnswerRequestDto request, Action<AnswerEntity>? preSaveAction = null);
    Task<ServiceResult> BulkUpsertAnswersAsync(string userId, BulkUpsertAnswersRequestDto requests);
    Task<ServiceResult> DeleteAnswer(string userId, Guid id);
}

public class AnswerService(GetToAnAnswerDbContext db, ILogger<AnswerService> logger) : AbstractService, IAnswerService
{
    public async Task<ServiceResult> CreateAnswer(string userId, CreateAnswerRequestDto request, Action<AnswerEntity>? preSaveAction = null)
    {
        try
        {
            logger.LogInformation("CreateAnswer started QuestionnaireId={QuestionnaireId} QuestionId={QuestionId}",
                request.QuestionnaireId, request.QuestionId);

            var access = db.HasAccessToEntity<QuestionEntity>(userId, request.QuestionId);
            if (access == EntityAccess.NotFound)
                return NotFound(ProblemTrace("We could not find that question", 404));
            if (access == EntityAccess.Deny)
                return Forbid(ProblemTrace("You do not have permission to do this", 403));

            var question = await db.Questions
                .FirstOrDefaultAsync(q => q.Id == request.QuestionId
                                          && q.QuestionnaireId == request.QuestionnaireId
                                          && !q.IsDeleted);

            var isQuestionFromQuestionnaire = question != null;

            if (!isQuestionFromQuestionnaire)
                return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                {
                    ["questionId"] = ["The question must belong to the specified questionnaire."]
                }));

            if (question.Type == QuestionType.VoteValue && !IsValidVoteValue(request.VoteValue))
                return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                {
                    ["voteValue"] = ["Answers to a yes or no question must have a yes or no vote value."]
                }));

            if (request.DestinationType != null && request.DestinationType != DestinationType.Auto)
            {
                switch (request.DestinationType)
                {
                    case DestinationType.Question when request.DestinationQuestionId == null:
                        return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                        {
                            ["destinationQuestionId"] =
                                ["The DestinationQuestionId field is required when DestinationType is Question."]
                        }));
                    case DestinationType.ExternalLink when request.DestinationUrl == null:
                        return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                        {
                            ["destinationUrl"] =
                                ["The DestinationUrl field is required when DestinationType is ExternalLink."]
                        }));
                    case DestinationType.CustomContent when request.DestinationContentId == null:
                        return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                        {
                            ["destinationContentId"] =
                                ["The DestinationContentId field is required when DestinationType is CustomContent."]
                        }));
                }
            }
            else
            {
                request.DestinationUrl = null;
                request.DestinationQuestionId = null;
                request.DestinationContentId = null;
            }

            if (request is { DestinationType: DestinationType.Question, DestinationQuestionId: not null })
            {
                if (request.QuestionId == request.DestinationQuestionId)
                    return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                    {
                        ["destinationQuestionId"] = ["You cannot branch to the same question."]
                    }));

                var isDestQuestionFromQuestionnaire = db.Questions.Any(q =>
                    q.Id == request.DestinationQuestionId &&
                    q.QuestionnaireId == request.QuestionnaireId &&
                    !q.IsDeleted);

                if (!isDestQuestionFromQuestionnaire)
                    return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                    {
                        ["destinationQuestionId"] =
                            ["The destination question must belong to the specified questionnaire."]
                    }));
            }

            var entity = new AnswerEntity
            {
                QuestionnaireId = request.QuestionnaireId,
                QuestionId = request.QuestionId,
                Content = request.Content,
                Description = request.Description,
                Priority = request.Priority,
                DestinationUrl = request.DestinationUrl,
                DestinationQuestionId = request.DestinationQuestionId,
                DestinationContentId = request.DestinationContentId,
                DestinationType = request.DestinationType == DestinationType.Auto ? null : request.DestinationType,
                VoteValue = request.VoteValue,
                CreatedBy = userId,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };
            
            preSaveAction?.Invoke(entity);

            db.Answers.Add(entity);
            await db.SaveChangesAsync();
            await db.ResetQuestionnaireToDraft(request.QuestionnaireId);

            logger.LogInformation("CreateAnswer succeeded AnswerId={AnswerId}", entity.Id);
            return Created(EntityToDto(entity));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CreateAnswer failed");
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public ServiceResult GetAnswer(string userId, Guid id)
    {
        try
        {
            logger.LogInformation("GetAnswer started AnswerId={AnswerId}", id);

            var access = db.HasAccessToEntity<AnswerEntity>(userId, id);
            if (access == EntityAccess.NotFound)
                return NotFound(ProblemTrace("We could not find that answer", 404));
            if (access == EntityAccess.Deny)
                return Forbid(ProblemTrace("You do not have permission to do this", 403));

            var answer = db.Answers.FirstOrDefault(q => q.Id == id && !q.IsDeleted);
            if (answer == null)
                return NotFound(ProblemTrace("We could not find that answer", 404));

            logger.LogInformation("GetAnswer succeeded AnswerId={AnswerId}", id);
            return Ok(EntityToDto(answer));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetAnswer failed AnswerId={AnswerId}", id);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public ServiceResult GetAnswers(string userId, Guid questionId)
    {
        try
        {
            logger.LogInformation("GetAnswers started QuestionId={QuestionId}", questionId);

            var access = db.HasAccessToEntity<QuestionEntity>(userId, questionId);
            if (access == EntityAccess.NotFound)
                return NotFound(ProblemTrace("We could not find that question", 404));
            if (access == EntityAccess.Deny)
                return Forbid(ProblemTrace("You do not have permission to do this", 403));

            var answers = db.Answers.Where(q => q.QuestionId == questionId && !q.IsDeleted);
            var list = answers.AsEnumerable().Select(EntityToDto).OrderBy(a => a.CreatedAt).ToList();

            logger.LogInformation("GetAnswers succeeded QuestionId={QuestionId} Count={Count}", questionId, list.Count);
            return Ok(list);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "GetAnswers failed QuestionId={QuestionId}", questionId);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public async Task<ServiceResult> UpdateAnswer(string userId, Guid id, UpdateAnswerRequestDto request, Action<AnswerEntity>? preSaveAction = null)
    {
        try
        {
            logger.LogInformation("UpdateAnswer started AnswerId={AnswerId}", id);

            var access = db.HasAccessToEntity<AnswerEntity>(userId, id);
            if (access == EntityAccess.NotFound)
                return NotFound(ProblemTrace("We could not find that answer", 404));
            if (access == EntityAccess.Deny)
                return Forbid(ProblemTrace("You do not have permission to do this", 403));

            var answer = db.Answers.FirstOrDefault(q => q.Id == id && !q.IsDeleted);
            if (answer == null)
                return NotFound(ProblemTrace("We could not find that answer", 404));

            var validationResult = ValidateUpdateAnswerRequest(answer, request);
            if (validationResult is not null)
                return validationResult;

            answer.Content = request.Content;
            answer.Description = request.Description ?? answer.Description ?? string.Empty;
            answer.DestinationUrl = request.DestinationUrl ?? answer.DestinationUrl;

            if (request.DestinationType == DestinationType.Auto)
            {
                answer.DestinationType = null;
            }
            else
            {
                answer.DestinationType = request.DestinationType ?? answer.DestinationType;
            }
            
            answer.DestinationQuestionId = request.DestinationQuestionId ?? answer.DestinationQuestionId;
            answer.DestinationContentId = request.DestinationContentId ?? answer.DestinationContentId;
            answer.Priority = request.Priority ?? answer.Priority;
            answer.VoteValue = request.VoteValue ?? answer.VoteValue;
            answer.UpdatedAt = DateTime.UtcNow;
            
            preSaveAction?.Invoke(answer);

            await db.SaveChangesAsync();
            await db.ResetQuestionnaireToDraft(answer.QuestionnaireId);

            logger.LogInformation("UpdateAnswer succeeded AnswerId={AnswerId}", id);
            return NoContent();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "UpdateAnswer failed AnswerId={AnswerId}", id);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    public async Task<ServiceResult> BulkUpsertAnswersAsync(string userId, BulkUpsertAnswersRequestDto requests)
    {
        foreach (var request in requests.Upserts)
        {
            if (request.Id is { } id)
            {
                var result = await UpdateAnswer(userId, id, new UpdateAnswerRequestDto
                {
                    Content = request.Content,
                    Description = request.Description,
                    DestinationType = request.DestinationType,
                    VoteValue = request.VoteValue,
                    DestinationQuestionId = request.DestinationQuestionId,
                    DestinationContentId = request.DestinationContentId,
                    DestinationUrl = request.DestinationUrl,
                    Priority = request.Priority,
                }, entity => entity.CreatedAt = DateTime.UtcNow);

                if (!result.IsSuccessStatusCode)
                {
                    return result;
                }
            }
            else
            {
                var result = await CreateAnswer(userId, new CreateAnswerRequestDto
                {
                    QuestionnaireId = requests.QuestionnaireId,
                    QuestionId = requests.QuestionId,
                    Content = request.Content,
                    Description = request.Description,
                    DestinationType = request.DestinationType,
                    VoteValue = request.VoteValue,
                    DestinationQuestionId = request.DestinationQuestionId,
                    DestinationContentId = request.DestinationContentId,
                    DestinationUrl = request.DestinationUrl,
                    Priority = request.Priority,
                });

                if (!result.IsSuccessStatusCode)
                {
                    return result;
                }
            }
        }
        
        return Ok();
    }

    public async Task<ServiceResult> DeleteAnswer(string userId, Guid id)
    {
        try
        {
            logger.LogInformation("DeleteAnswer started AnswerId={AnswerId}", id);

            var access = db.HasAccessToEntity<AnswerEntity>(userId, id);
            if (access == EntityAccess.NotFound)
                return NotFound(ProblemTrace("We could not find that answer", 404));
            if (access == EntityAccess.Deny)
                return Forbid(ProblemTrace("You do not have permission to do this", 403));

            var answer = db.Answers.FirstOrDefault(q => q.Id == id);
            if (answer == null)
                return NotFound(ProblemTrace("We could not find that answer", 404));

            answer.IsDeleted = true;
            answer.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync();

            logger.LogInformation("DeleteAnswer succeeded AnswerId={AnswerId} traceId={TraceId}", id,
                Activity.Current?.TraceId.ToString());
            return NoContent();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "DeleteAnswer failed AnswerId={AnswerId}", id);
            return Problem(ProblemTrace("Something went wrong. Try again later.", 500));
        }
    }

    private ServiceResult? ValidateUpdateAnswerRequest(AnswerEntity answer, UpdateAnswerRequestDto request)
    {
        switch (request.DestinationType)
        {
            case DestinationType.Question when request.DestinationQuestionId == null:
                return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                {
                    ["destinationQuestionId"] =
                        ["The DestinationQuestionId field is required when DestinationType is Question."]
                }));
            case DestinationType.ExternalLink when request.DestinationUrl == null:
                return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                {
                    ["destinationUrl"] =
                        ["The DestinationUrl field is required when DestinationType is ExternalLink."]
                }));
            case DestinationType.CustomContent when request.DestinationContentId == null:
                return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                {
                    ["destinationContentId"] =
                        ["The DestinationContentId field is required when DestinationType is CustomContent."]
                }));
        }

        if (request is { DestinationType: DestinationType.Question, DestinationQuestionId: not null })
        {
            if (answer.QuestionId == request.DestinationQuestionId)
                return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                {
                    ["destinationQuestionId"] = ["You cannot branch to the same question."]
                }));

            var isQuestionFromQuestionnaire = db.Questions.Any(q =>
                q.Id == request.DestinationQuestionId &&
                q.QuestionnaireId == answer.QuestionnaireId &&
                !q.IsDeleted);

            if (!isQuestionFromQuestionnaire)
                return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
                {
                    ["destinationQuestionId"] =
                        ["The destination question must belong to the specified questionnaire."]
                }));
        }

        var questionType = db.Questions
            .Where(q => q.Id == answer.QuestionId)
            .Select(q => q.Type)
            .FirstOrDefault();

        if (questionType == QuestionType.VoteValue && !IsValidVoteValue(request.VoteValue ?? answer.VoteValue))
            return BadRequest(ValidationProblemTrace(new Dictionary<string, string[]>
            {
                ["voteValue"] = ["Answers to a yes or no question must have a yes or no vote value."]
            }));

        return null;
    }

    private static bool IsValidVoteValue(VoteValue? voteValue) => voteValue is { } value && Enum.IsDefined(value);

    private static AnswerDto EntityToDto(AnswerEntity entity)
    {
        return new AnswerDto
        {
            Id = entity.Id,
            Content = entity.Content,
            Description = entity.Description,
            DestinationUrl = entity.DestinationUrl,
            DestinationType = entity.DestinationType,
            VoteValue = entity.VoteValue,
            DestinationQuestionId = entity.DestinationQuestionId,
            DestinationContentId = entity.DestinationContentId,
            QuestionId = entity.QuestionId,
            QuestionnaireId = entity.QuestionnaireId,
            Priority = entity.Priority,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };
    }
}