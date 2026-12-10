namespace Admin.Pages.Contents;

public record ContentFormModel(
    string? QuestionnaireTitle,
    string? BackLinkSlug,
    string? ContentTitle,
    string? ContentValue,
    string? SecondaryContentValue,
    bool ShowResultsSummary,
    string? ContentRefName,
    string ResultsSummaryHint,
    string SaveHandler,
    bool ShowDelete,
    string? NoResultContentValue,
    bool HasVoteValueQuestion);
