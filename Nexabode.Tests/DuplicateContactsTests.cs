using Nexabode.Models;
using Nexabode.Services;
using Xunit;

public class DuplicateContactsTests
{
    private static void Add(TestDb test, string name, string? contact)
    {
        using var db = test.Create();
        db.Tenants.Add(new Tenant { FullName = name, Contact = contact });
        db.SaveChanges();
    }

    [Fact]
    public void ANumberAnotherTenantHas_IsFound()
    {
        using var test = new TestDb();
        Add(test, "Tenant 1", "+63 947 698 3478");
        using var db = test.Create();
        Assert.Equal(new[] { "Tenant 1" }, DuplicateContacts.Find(db, "+63 947 698 3478", 0));
    }

    [Fact]
    public void TheSameNumber_IsFoundHoweverItIsWritten()
    {
        using var test = new TestDb();
        Add(test, "Tenant 1", "+63 947 698 3478");
        using var db = test.Create();
        Assert.Single(DuplicateContacts.Find(db, "0947 698 3478", 0));
    }

    [Fact]
    public void WhenEditing_TheTenantsOwnNumber_IsNotADuplicate()
    {
        using var test = new TestDb();
        Add(test, "Tenant 1", "0947 698 3478");
        using var db = test.Create();
        var id = db.Tenants.Single().Id;
        Assert.Empty(DuplicateContacts.Find(db, "0947 698 3478", id));
    }

    [Fact]
    public void ADifferentNumber_OrNoNumber_IsNotADuplicate()
    {
        using var test = new TestDb();
        Add(test, "Tenant 1", "0947 698 3478");
        Add(test, "Tenant 2", null);
        using var db = test.Create();
        Assert.Empty(DuplicateContacts.Find(db, "0917 555 0102", 0));
        Assert.Empty(DuplicateContacts.Find(db, "", 0));
        Assert.Empty(DuplicateContacts.Find(db, null, 0));
    }

    [Fact]
    public void EveryTenantWithTheNumber_IsNamed()
    {
        using var test = new TestDb();
        Add(test, "Tenant 2", "0947 698 3478");
        Add(test, "Tenant 1", "+63 947 698 3478");
        using var db = test.Create();
        Assert.Equal(new[] { "Tenant 1", "Tenant 2" }, DuplicateContacts.Find(db, "0947 698 3478", 0));
    }

    [Fact]
    public void TheWarning_NamesTheOthersAndStillAllowsSaving()
    {
        var text = DuplicateContacts.Warning("0947 698 3478", new[] { "Tenant 1", "Tenant 2" });
        Assert.Contains("already the contact number of Tenant 1 and Tenant 2", text);
        Assert.Contains("share a phone", text);
    }
}
