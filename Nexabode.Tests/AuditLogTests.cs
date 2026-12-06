using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

// The fuller change history: what is written for sign-ins, archiving, reminders and backups, how the history is
// narrowed by person and date, and what the CSV export contains.
public class AuditLogTests
{
    private static readonly DateTime T = new(2026, 12, 6, 9, 20, 0);

    private static AuditItem Item(int id, string type, string field, string? old, string? @new,
                                  string reason = "A reason", string by = "Kurt", int? tenant = null) =>
        new(id, T, by, type, field, old, @new, reason, false, tenant);

    private static AuditLogEntry Entry(string by, DateTime at, string field = "Created") =>
        new() { Administrator = by, ChangedAt = at, EntityType = "Room", EntityId = 1, Field = field, Reason = "A reason" };

    // ---------- What is written ----------

    [Fact]
    public void AWrongPassword_IsWrittenDown_WithoutWhatWasTyped()
    {
        using var test = new TestDb();
        Assert.Null(AuthService.CreateFirstOwner("kurt", "Sunflower-Lamp-42", RecoveryCodeRules.Generate(RecoveryCodeRules.EmergencyKeyLength)));

        AuthService.SignIn("kurt", "not-the-password");
        AuthService.SignIn("hunter2-typed-in-the-wrong-box", "x");

        using var db = test.Create();
        var failures = db.AuditLog.Where(a => a.EntityType == "Security" && a.Field == "Failed sign-in").OrderBy(a => a.Id).ToList();
        Assert.Equal(2, failures.Count);
        Assert.Contains("kurt", failures[0].Reason);                          // the saved account's name
        Assert.StartsWith("No account has the username", failures[1].Reason);  // never the typed text
        Assert.DoesNotContain(db.AuditLog.ToList(), a => (a.Reason + a.OldValue + a.NewValue).Contains("hunter2"));
        Assert.All(failures, a => Assert.Equal("(sign-in screen)", a.Administrator));
    }

    [Fact]
    public void AGoodSignIn_IsNotWrittenByTheService_ButByTheScreenOnceThePersonIsIn()
    {
        using var test = new TestDb();
        Assert.Null(AuthService.CreateFirstOwner("kurt", "Sunflower-Lamp-42", RecoveryCodeRules.Generate(RecoveryCodeRules.EmergencyKeyLength)));

        Assert.Equal(SignInStatus.Success, AuthService.SignIn("kurt", "Sunflower-Lamp-42").Status);

        using (var db = test.Create())
            Assert.DoesNotContain(db.AuditLog, a => a.Field == "Signed in");

        AuditService.RecordQuietly("Security", "Signed in", null, "Owner", "Signed in as Owner", administrator: "kurt");

        using var after = test.Create();
        var row = after.AuditLog.Single(a => a.Field == "Signed in");
        Assert.Equal("kurt", row.Administrator);
        Assert.Equal("Owner", row.NewValue);
    }

    [Fact]
    public void ArchivingSeveralCharges_IsOneRecord_AndNothingChangesWhenAlreadyArchived()
    {
        using var test = new TestDb();
        int a, b;
        using (var db = test.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db, "Ana Cruz");
            a = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), "2026-11").Id;
            b = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 12, 5), "2026-12").Id;
        }

        Assert.Equal(2, ArchiveActions.Charges(new[] { a, b }, true));
        Assert.Equal(0, ArchiveActions.Charges(new[] { a, b }, true));   // nothing left to change, so nothing recorded

        using var check = test.Create();
        var record = check.AuditLog.Single(x => x.EntityType == "Charge" && x.Field == "Archived");
        Assert.Equal("2 charges", record.NewValue);
        Assert.All(check.Charges.ToList(), c => Assert.True(c.IsArchived));
    }

    [Fact]
    public void ArchivingOneCharge_NamesItAndItsTenant_AndUnarchivingIsRecordedToo()
    {
        using var test = new TestDb();
        int id, tenantId;
        using (var db = test.Create())
        {
            var (tenant, stay) = Seed.TenantWithStay(db, "Ana Cruz");
            tenantId = tenant.Id;
            id = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), "2026-11").Id;
        }

        ArchiveActions.Charges(new[] { id }, true);
        ArchiveActions.Charges(new[] { id }, false);

        using var check = test.Create();
        var rows = check.AuditLog.Where(x => x.EntityType == "Charge").OrderBy(x => x.Id).ToList();
        Assert.Equal(new[] { "Archived", "Unarchived" }, rows.Select(r => r.Field).ToArray());
        Assert.All(rows, r => { Assert.Equal(id, r.EntityId); Assert.Equal(tenantId, r.TenantId); });
        Assert.Equal("November 2026 rent (Ana Cruz)", rows[0].NewValue);
        Assert.False(check.Charges.Single().IsArchived);
    }

    [Fact]
    public void ArchivingAPayment_NamesItsReceipt()
    {
        using var test = new TestDb();
        int id;
        using (var db = test.Create())
        {
            var (tenant, _) = Seed.TenantWithStay(db, "Ana Cruz");
            var payment = new Payment { TenantId = tenant.Id, Amount = 1500, PaymentDate = new DateOnly(2026, 12, 1), ReceiptNo = "RCT-2026-00042" };
            db.Payments.Add(payment);
            db.SaveChanges();
            id = payment.Id;
        }

        Assert.Equal(1, ArchiveActions.Payments(new[] { id }, true));

        using var check = test.Create();
        Assert.Equal("Receipt RCT-2026-00042, ₱1,500.00 (Ana Cruz)",
                     check.AuditLog.Single(x => x.EntityType == "Payment" && x.Field == "Archived").NewValue);
    }

    [Fact]
    public void ArchivingUtilityBills_IsRecorded()
    {
        using var test = new TestDb();
        int id;
        using (var db = test.Create())
        {
            var bill = new UtilityBill { UtilityType = "Electricity", BillingMonth = "2026-11", TotalAmount = 3200 };
            db.UtilityBills.Add(bill);
            db.SaveChanges();
            id = bill.Id;
        }

        ArchiveActions.UtilityBills(new[] { id }, true);

        using var check = test.Create();
        Assert.Equal("Electricity, November 2026, ₱3,200.00",
                     check.AuditLog.Single(x => x.EntityType == "UtilityBill" && x.Field == "Archived").NewValue);
    }

    [Fact]
    public void RecordQuietly_WritesOneEntry()
    {
        using var test = new TestDb();

        AuditService.RecordQuietly("Backup", "Restored", null, "a.nexabak", "Data replaced by this backup.", administrator: "kurt");

        using var db = test.Create();
        var row = db.AuditLog.Single();
        Assert.Equal(("Backup", "Restored", "a.nexabak", "kurt"), (row.EntityType, row.Field, row.NewValue, row.Administrator));
    }

    // ---------- Narrowing by person and date ----------

    [Fact]
    public void Load_NarrowsByPerson()
    {
        using var test = new TestDb();
        using var db = test.Create();
        db.AuditLog.AddRange(Entry("kurt", T), Entry("ana", T), Entry("kurt", T.AddHours(1)));
        db.SaveChanges();

        Assert.Equal(2, AuditLogQuery.Load(db, person: "kurt").Entries.Count);
        Assert.Equal(3, AuditLogQuery.Load(db, person: null).Entries.Count);
        Assert.Equal(3, AuditLogQuery.Load(db, person: "").Entries.Count);
        Assert.Equal(new[] { "ana", "kurt" }, AuditLogQuery.People(db));
    }

    [Fact]
    public void Load_DatesIncludeBothTheirOwnDays()
    {
        using var test = new TestDb();
        using var db = test.Create();
        db.AuditLog.AddRange(
            Entry("kurt", new DateTime(2026, 12, 4, 23, 59, 0)),   // the day before
            Entry("kurt", new DateTime(2026, 12, 5, 0, 0, 0)),     // first moment of From
            Entry("kurt", new DateTime(2026, 12, 6, 23, 59, 0)),   // last moment of To
            Entry("kurt", new DateTime(2026, 12, 7, 0, 0, 0)));    // the day after
        db.SaveChanges();

        var page = AuditLogQuery.Load(db, fromDay: new DateOnly(2026, 12, 5), toDay: new DateOnly(2026, 12, 6));
        Assert.Equal(2, page.Entries.Count);
        Assert.Equal(1, AuditLogQuery.Load(db, fromDay: new DateOnly(2026, 12, 7)).Entries.Count);
        Assert.Equal(1, AuditLogQuery.Load(db, toDay: new DateOnly(2026, 12, 4)).Entries.Count);
    }

    [Fact]
    public void Load_IsNewestFirst_AndSaysWhenOlderRecordsWereLeftOut()
    {
        using var test = new TestDb();
        using var db = test.Create();
        db.AuditLog.AddRange(Entry("kurt", T, "one"), Entry("kurt", T, "two"), Entry("kurt", T, "three"));
        db.SaveChanges();

        var page = AuditLogQuery.Load(db, limit: 2);
        Assert.Equal(new[] { "three", "two" }, page.Entries.Select(e => e.Field).ToArray());
        Assert.True(page.HasMore);
        Assert.False(AuditLogQuery.Load(db, limit: 3).HasMore);
    }

    // ---------- Wording ----------

    [Fact]
    public void TheNewEvents_ReadAsSentences()
    {
        Assert.Equal("Archived: November 2026 rent (Ana Cruz)", AuditWording.Describe(Item(1, "Charge", "Archived", null, "November 2026 rent (Ana Cruz)")));
        Assert.Equal("Unarchived: 12 charges", AuditWording.Describe(Item(1, "Charge", "Unarchived", null, "12 charges")));
        Assert.Equal("Reminder added: Pay water", AuditWording.Describe(Item(1, "Reminder", "Added", null, "Pay water")));
        Assert.Equal("Reminder marked done: Pay water", AuditWording.Describe(Item(1, "Reminder", "Done", "Pay water", null)));
        Assert.Equal("Reminder deleted: Pay water", AuditWording.Describe(Item(1, "Reminder", "Deleted", "Pay water", null)));
        Assert.Equal("Backup restored: a.nexabak", AuditWording.Describe(Item(1, "Backup", "Restored", null, "a.nexabak")));
        Assert.Equal("Signed in", AuditWording.Describe(Item(1, "Security", "Signed in", null, "Owner")));
        Assert.Equal("Failed sign-in", AuditWording.Describe(Item(1, "Security", "Failed sign-in", null, null)));
    }

    [Fact]
    public void ArchivingAndReminders_AreHousekeeping_ButRealEventsAreNot()
    {
        Assert.True(AuditWording.IsHousekeeping("Charge", "Archived"));
        Assert.True(AuditWording.IsHousekeeping("UtilityBill", "Unarchived"));
        Assert.True(AuditWording.IsHousekeeping("Reminder", "Added"));
        Assert.False(AuditWording.IsHousekeeping("Payment", "Recorded"));
        Assert.False(AuditWording.IsHousekeeping("Charge", "Rent 2026-11: voided"));
    }

    [Fact]
    public void WhenNobodyTypedAReason_TheCardSaysDetails()
    {
        Assert.Equal("Details", AuditWording.ReasonLabel("Security", "Signed in"));
        Assert.Equal("Details", AuditWording.ReasonLabel("Payment", "Archived"));
        Assert.Equal("Details", AuditWording.ReasonLabel("Payment", "Receipt printed"));
        Assert.Equal("Reason", AuditWording.ReasonLabel("Charge", "Rent 2026-11: amount"));
        Assert.Equal("Reason", AuditWording.ReasonLabel("Payment", "Recorded"));

        var events = AuditWording.Group(new[] { Item(1, "Security", "Signed out", null, null, "Logged out") });
        Assert.Equal("Details", events.Single().ReasonLabel);
    }

    [Fact]
    public void ArchiveSummary_NamesOneRecord_OrCountsMany()
    {
        Assert.Equal("A", AuditWording.ArchiveSummary("Charge", new[] { "A" }));
        Assert.Equal("3 charges", AuditWording.ArchiveSummary("Charge", new[] { "a", "b", "c" }));
        Assert.Equal("2 payments", AuditWording.ArchiveSummary("Payment", new[] { "a", "b" }));
        Assert.Equal("2 utility bills", AuditWording.ArchiveSummary("UtilityBill", new[] { "a", "b" }));
    }

    // ---------- Export ----------

    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+1", "'+1")]
    [InlineData("@x", "'@x")]
    [InlineData("-cmd", "'-cmd")]
    [InlineData("-50.00", "-50.00")]        // a negative number is not a formula
    [InlineData("=1,2", "\"'=1,2\"")]
    public void Cell_QuotesText_AndNeutralisesFormulas(string raw, string expected) =>
        Assert.Equal(expected, AuditExport.Cell(raw));

    [Fact]
    public void EventsCsv_HasAHeaderAndOneRowForEachAction()
    {
        var events = AuditWording.Group(new[]
        {
            Item(2, "Security", "Failed sign-in", null, null, "Wrong password for the account \"kurt\"", by: "(sign-in screen)"),
            Item(1, "Tenant", "Added", null, "Ana Cruz", "New tenant", tenant: 7)
        });

        var lines = AuditExport.EventsCsv(events, id => id == 7 ? "Ana Cruz" : "").Split("\r\n");

        Assert.Equal(string.Join(",", AuditExport.EventHeaders), lines[0]);
        Assert.Equal("2026-12-06 09:20,(sign-in screen),Security,,Failed sign-in,,\"Wrong password for the account \"\"kurt\"\"\",", lines[1]);
        Assert.Equal("2026-12-06 09:20,Kurt,Stay,Ana Cruz,Tenant added: Ana Cruz,,New tenant,", lines[2]);
        Assert.Equal("", lines[3]);
    }

    [Fact]
    public void RecordsCsv_KeepsTheRawFieldsAndValues()
    {
        var csv = AuditExport.RecordsCsv(
            new[] { Item(9, "Charge", "Rent 2026-11: amount", "50.00", "1100.00", "Fix", tenant: 1) }, _ => "Ana Cruz");

        var lines = csv.Split("\r\n");
        Assert.Equal(string.Join(",", AuditExport.RecordHeaders), lines[0]);
        Assert.Equal("2026-12-06 09:20,Kurt,Ana Cruz,Charge,Billing,Rent 2026-11: amount,50.00,1100.00,Fix,", lines[1]);
    }

    [Fact]
    public void ATypedReasonThatLooksLikeAFormula_IsNeutralisedInTheFile()
    {
        var events = AuditWording.Group(new[] { Item(1, "Tenant", "Phone", "1", "2", "=HYPERLINK(\"http://x\")") });
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\"", AuditExport.EventsCsv(events, _ => ""));
    }

    [Fact]
    public void FileName_HasTheDate_AndTheKindWhenFiltered()
    {
        Assert.Equal("Nexabode-history-2026-12-06.csv", AuditExport.FileName(T));
        Assert.Equal("Nexabode-history-2026-12-06-Payment.csv", AuditExport.FileName(T, "Payment"));
    }
}
