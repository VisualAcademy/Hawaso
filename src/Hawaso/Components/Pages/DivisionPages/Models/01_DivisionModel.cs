namespace Hawaso.Components.Pages.DivisionPages.Models;

/// <summary>부서 관리 EF Core 강의용 모델 (dbo.Divisions).</summary>
public class DivisionModel
{
    public long Id { get; set; }
    public bool? Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? Name { get; set; }
}
