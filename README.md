# FontManager

Een moderne Windows-desktopapplicatie om alle op de computer aanwezige fonts te detecteren, te bekijken, te installeren en te verwijderen.

**Fase 1** (dit is de huidige stand) bevat:

- Detectie van alle geïnstalleerde fonts (systeem + per-gebruiker), gegroepeerd per familie.
- Een lijst met per font de naam (gerenderd in het font zelf) en een status-badge.
- Een detailpaneel met een uitgebreide voorbeeldtekst (pangram, cijfers, leestekens, diakritische tekens) plus een vrij invoerveld en een lettergrootte-schuifregelaar.
- Fonts installeren (.ttf/.otf) en weer verwijderen — voor de huidige gebruiker, zonder adminrechten.
- Taalwissel tussen Nederlands (standaard), Engels en Duits, opgeslagen in ResX-bestanden.
- Thema-wissel tussen een licht en een donker thema, direct toegepast zonder herstart.

Zie `docs/Architectuur-en-Ontwerp.md` voor het volledige ontwerp en de fasering (Fase 2: tags, categorieën, projecten, mappen-overzicht; Fase 3: extra kleurthema's, systeembrede installatie, performance-afwerking).

## Bouwen

Vereisten:

- Windows 10/11
- Visual Studio 2022 (17.8+) met de workload ".NET Desktop Development", of de .NET 8 SDK.

Stappen:

1. Open `FontManager.sln` in Visual Studio.
2. Stel `FontManager.App` in als opstartproject (rechtermuisknop → "Set as Startup Project").
3. Bouwen en starten (F5).

Via de command line:

```
dotnet build FontManager.sln
dotnet run --project src/FontManager.App/FontManager.App.csproj
```

## Projectstructuur

```
src/FontManager.Core     — modellen en services (fontdetectie, installeren/verwijderen, instellingen)
src/FontManager.App      — WPF-UI (views, viewmodels, thema's, ResX-vertalingen)
tests/FontManager.Tests  — unit tests voor Core-logica
docs/                    — gespiegelde ontwerpdocumentatie
```

## Bekende beperkingen (Fase 1)

- Alleen per-gebruiker installeren/verwijderen; systeembrede (machine-wide) fonts worden getoond maar kunnen nog niet via de app verwijderd worden (vereist adminrechten, volgt in Fase 3).
- Alleen .ttf en .otf worden ondersteund bij installeren.
- Er is nog geen categorisatie, tags, projectkoppeling of mappenoverzicht — dat komt in Fase 2.
- Er zijn nu twee thema's (licht/donker); de overige kleuren (rood/blauw/groen/lime) volgen in Fase 3.
