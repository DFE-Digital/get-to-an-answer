namespace Common.Domain.Request.Update;

public class UpdateContentRequestDto
{
    public string? Title { get; set; }
    public string? Content { get; set; }
    [System.ComponentModel.DataAnnotations.MaxLength(10000, ErrorMessage = "No result content must be 10000 characters or fewer")]
    public string? NoResultContent { get; set; }
    public bool ClearNoResultContent { get; set; }
    [System.ComponentModel.DataAnnotations.MaxLength(10000, ErrorMessage = "Secondary content must be 10000 characters or fewer")]
    public string? SecondaryContent { get; set; }
    public bool ClearSecondaryContent { get; set; }
    public string? ReferenceName { get; set; }
    public bool? ShowResultsSummary { get; set; }
} 
