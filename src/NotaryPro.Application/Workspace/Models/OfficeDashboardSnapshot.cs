namespace NotaryPro.Application.Workspace.Models;

public sealed record OfficeDashboardSnapshot(
    int TotalFiles,
    int OpenFiles,
    int TotalMovements,
    int MovementsRecordedToday);
