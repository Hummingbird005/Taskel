using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>
/// Whether a project is at risk (idea b), from its figures: a rule simple enough to explain in the manual.
/// <list type="bullet">
/// <item><b>High</b>: the end date passed with tasks open; or 3 or more tasks overdue, or a quarter of the open ones;
/// or the end within 7 days with half of the tasks or more still open.</item>
/// <item><b>Watch</b>: any task overdue; a milestone late; or the end within 14 days with a third of the tasks or more
/// still open.</item>
/// </list>
/// </summary>
public static class ProjectRisks
{
    public const int ManyOverdue = 3;

    public static (ProjectRisk Risk, List<ProjectRiskReason> Reasons) Assess(int open, int overdue, int completed, int? daysLeft,
        int lateMilestones = 0)
    {
        var reasons = new List<ProjectRiskReason>();
        var high = false;
        var total = open + completed;
        var openShare = total == 0 ? 0 : (double)open / total;

        if (overdue > 0)
        {
            reasons.Add(ProjectRiskReason.Overdue);
            if (overdue >= ManyOverdue || overdue * 4 >= open) high = true;
        }
        if (open > 0 && daysLeft is { } days)
        {
            if (days < 0)
            {
                reasons.Add(ProjectRiskReason.PastEnd);
                high = true;
            }
            else if ((days <= 7 && openShare >= 0.5) || (days <= 14 && openShare >= 1.0 / 3))
            {
                reasons.Add(ProjectRiskReason.EndNear);
                if (days <= 7 && openShare >= 0.5) high = true;
            }
        }
        if (lateMilestones > 0) reasons.Add(ProjectRiskReason.MilestoneLate);
        return (reasons.Count == 0 ? ProjectRisk.None : high ? ProjectRisk.High : ProjectRisk.Watch, reasons);
    }
}
