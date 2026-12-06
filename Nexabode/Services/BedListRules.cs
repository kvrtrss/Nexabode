using Nexabode.Models;

namespace Nexabode.Services;

// How the bed lists in the Move in and Edit stay windows are ordered. Pure logic, no screen code.
public static class BedListRules
{
    // The beds somebody is in now, or has booked for a later date. They are not offered for a new move-in at all.
    public static List<int> TakenBedIds(Nexabode.Data.AppDbContext db, DateOnly today) =>
        db.Occupancies.CurrentOrUpcoming(today).Select(o => o.BedId).Distinct().ToList();

    // Floor first (basement, ground, 1, 2, ... then no floor last), then room, then bed.
    // Room and bed names are compared the way a person reads them, so "Room 2" comes before "Room 10".
    // The beds must have their Room loaded.
    public static List<Bed> Order(IEnumerable<Bed> beds) =>
        beds.OrderBy(b => b.Room.Floor, Comparer<string?>.Create(FloorRules.Compare))
            .ThenBy(b => b.Room.RoomName, Comparer<string>.Create((x, y) => NaturalCompare(x, y)))
            .ThenBy(b => b.BedLabel, Comparer<string>.Create((x, y) => NaturalCompare(x, y)))
            .ToList();

    // Compares text but reads runs of digits as numbers, ignoring case and leading zeros.
    public static int NaturalCompare(string? a, string? b)
    {
        a ??= "";
        b ??= "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int startA = i, startB = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;

                var numA = a.Substring(startA, i - startA).TrimStart('0');
                var numB = b.Substring(startB, j - startB).TrimStart('0');
                if (numA.Length != numB.Length) return numA.Length.CompareTo(numB.Length);

                var byDigits = string.CompareOrdinal(numA, numB);
                if (byDigits != 0) return byDigits;
            }
            else
            {
                var byChar = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (byChar != 0) return byChar;
                i++;
                j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);   // whichever has text left over comes after
    }
}
