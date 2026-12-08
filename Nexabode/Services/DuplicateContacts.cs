using Nexabode.Data;

namespace Nexabode.Services;

// Two tenants with the same contact number. This is a warning, never a block: housemates, couples and family members
// often share one phone, so the number alone does not prove it is a mistake. The administrator is told who else has the
// number and decides.
public static class DuplicateContacts
{
    // Numbers shorter than this are not compared (old records may hold partial or free-text values).
    private const int MinKeyLength = 7;

    // Names of the other tenants who already have this number. The same number is found however it is written
    // (0917 555 0102 and +63 917 555 0102 are the same). 'exceptId' is the tenant being edited (0 when adding).
    public static List<string> Find(AppDbContext db, string? contact, int exceptId)
    {
        var key = PhoneRules.SearchKey(contact);
        if (key.Length < MinKeyLength) return new List<string>();

        return db.Tenants
            .Where(t => t.Id != exceptId && t.Contact != null && t.Contact != "")
            .AsEnumerable()
            .Where(t => PhoneRules.SearchKey(t.Contact) == key)
            .OrderBy(t => t.FullName)
            .Select(t => t.FullName)
            .ToList();
    }

    // The question shown before saving.
    public static string Warning(string contact, IReadOnlyList<string> others) =>
        $"{contact.Trim()} is already the contact number of {ClashWarnings.JoinNames(others)}.\n\n" +
        "This is fine if they share a phone (family, a couple or housemates). " +
        "If it was a typing mistake, select Go back and correct the number.";

    // Shown in the form when the warning was not accepted, so the window stays open for a correction.
    public const string NotAccepted = "Contact number not saved yet. Change the number, or select the button again to keep it.";
}
