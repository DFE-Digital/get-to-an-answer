namespace Common.Domain;

public class ContentDto
{
    public Guid Id { get; set; }
    public Guid QuestionnaireId { get; set; }
    public required string Title { get; set; }
    public required string Content { get; set; }
    public string? NoResultContent { get; set; }

    public string? SecondaryContent { get; set; }

    public string? ReferenceName { get; set; }

    public bool ShowResultsSummary { get; set; }

    public DateTime CreatedAt { get; set; }
    
    public DateTime UpdatedAt { get; set; }
}