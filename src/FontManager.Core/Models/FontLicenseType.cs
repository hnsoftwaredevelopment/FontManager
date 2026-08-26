namespace FontManager.Core.Models;

/// <summary>
/// Licentietype-subcategorie (zie §6 van het ontwerp). Uitsluitend handmatig in te stellen: er
/// is (nog) geen betrouwbare automatische detectie — dat zou het uitlezen van de EULA-
/// omschrijvingsvelden in de naam-tabel (name-tabel-ID's 13/14) vereisen, wat niet is
/// geïmplementeerd. <see cref="Unknown"/> is dus altijd de startwaarde totdat de gebruiker zelf
/// een keuze maakt.
/// </summary>
public enum FontLicenseType
{
    Unknown,
    FreeCommercial,
    PersonalUse,
    Trial,
    CommercialPaid
}
