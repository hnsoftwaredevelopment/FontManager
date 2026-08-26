namespace FontManager.Core.Models;

/// <summary>
/// Combineert een <see cref="Project"/> met de gebruikscontext-labels van één specifieke
/// fontfamilie binnen dat project (zie §12.18 en <see cref="Services.FontProjectStore.GetProjectsByFamily"/>).
/// Gebruikt om <c>FontFamilyViewModel.Projects</c> op te bouwen zonder dat de UI-laag zelf
/// database-queries hoeft uit te voeren.
/// </summary>
/// <param name="Project">Het gekoppelde project.</param>
/// <param name="Usages">Gebruikscontext-labels van déze familie binnen dit project, bv. "Applicatie Header", "Help teksten". Kan leeg zijn.</param>
public sealed record ProjectMembership(Project Project, IReadOnlyList<string> Usages);
