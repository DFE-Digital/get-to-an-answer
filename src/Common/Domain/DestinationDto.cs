using Common.Enum;

namespace Common.Domain;

public class DestinationDto
{
    public DestinationType? Type { get; set; }
    public string? Title { get; set; }
    public string? Content { get; set; } // Markdown
    public string? SecondaryContent { get; set; } // Markdown
    public string? NoResultContent { get; set; } // Markdown
    public string? ReferenceName { get; set; }
    public bool ShowResultsSummary { get; set; }
    public QuestionDto? Question { get; set; }
     public List<Guid> PreviouslySelectedAnswerIds { get; set; } = new();

}