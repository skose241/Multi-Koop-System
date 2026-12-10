using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Veterinary.Domain;

internal sealed class AnimalConfiguration : IEntityTypeConfiguration<Animal>
{
    public void Configure(EntityTypeBuilder<Animal> b)
    {
        b.ToTable("vet_animals", t =>
        {
            t.HasCheckConstraint("ck_vet_animals_ear_tag", "ear_tag ~ '^[A-Z0-9-]{4,20}$'");
            t.HasCheckConstraint("ck_vet_animals_one_owner", "(owner_household_id IS NOT NULL)::int + (owner_customer_id IS NOT NULL)::int = 1");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.EarTag).HasMaxLength(20).IsRequired();
        b.Property(x => x.Species).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.Sex).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.TurkvetStatus).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.Breed).HasMaxLength(60);
        b.Property(x => x.Name).HasMaxLength(60);
        b.Property(x => x.TurkvetRef).HasMaxLength(60);
        // Küpe numarası tekil (normalize edilmiş değer üzerinde).
        b.HasIndex(x => x.EarTag).IsUnique().HasDatabaseName("ux_vet_animals_ear_tag");
        b.HasIndex(x => x.OwnerHouseholdId);
        b.HasIndex(x => x.OwnerCustomerId);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.OwnerHouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<VetCustomer>().WithMany().HasForeignKey(x => x.OwnerCustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AnimalOwnershipConfiguration : IEntityTypeConfiguration<AnimalOwnership>
{
    public void Configure(EntityTypeBuilder<AnimalOwnership> b)
    {
        b.ToTable("vet_animal_ownerships", t =>
            t.HasCheckConstraint("ck_vet_animal_ownerships_one_owner", "(household_id IS NOT NULL)::int + (customer_id IS NOT NULL)::int = 1"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasIndex(x => new { x.AnimalId, x.ValidFrom });
        // Hayvan başına tek güncel sahiplik.
        b.HasIndex(x => x.AnimalId).IsUnique().HasFilter("valid_to IS NULL").HasDatabaseName("ux_vet_animal_ownerships_current");
        b.HasOne<Animal>().WithMany().HasForeignKey(x => x.AnimalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<VetCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetCustomerConfiguration : IEntityTypeConfiguration<VetCustomer>
{
    public void Configure(EntityTypeBuilder<VetCustomer> b)
    {
        b.ToTable("vet_customers");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Phone).HasMaxLength(13).IsRequired();
        b.Property(x => x.Village).HasMaxLength(100);
        b.Property(x => x.Note).HasMaxLength(300);
        // Aynı veterinerin aynı telefonlu ikinci müşterisi olmaz (başka veterinerin müşterisiyle ilgisi yoktur).
        b.HasIndex(x => new { x.VetUserId, x.Phone }).IsUnique().HasDatabaseName("ux_vet_customers_vet_phone");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.VetUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetPriceItemConfiguration : IEntityTypeConfiguration<VetPriceItem>
{
    public void Configure(EntityTypeBuilder<VetPriceItem> b)
    {
        b.ToTable("vet_price_items");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Unit).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.HasIndex(x => new { x.VetUserId, x.Kind, x.Name }).IsUnique().HasDatabaseName("ux_vet_price_items_vet_kind_name");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.VetUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetPriceVersionConfiguration : IEntityTypeConfiguration<VetPriceVersion>
{
    public void Configure(EntityTypeBuilder<VetPriceVersion> b)
    {
        b.ToTable("vet_price_versions", t => t.HasCheckConstraint("ck_vet_price_versions_price", "price >= 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Price).HasPrecision(18, 4);
        b.HasIndex(x => new { x.PriceItemId, x.ValidFrom });
        b.HasOne<VetPriceItem>().WithMany().HasForeignKey(x => x.PriceItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetRecordConfiguration : IEntityTypeConfiguration<VetRecord>
{
    public void Configure(EntityTypeBuilder<VetRecord> b)
    {
        b.ToTable("vet_records", t =>
        {
            t.HasCheckConstraint("ck_vet_records_one_party", "(household_id IS NOT NULL)::int + (customer_id IS NOT NULL)::int = 1");
            t.HasCheckConstraint("ck_vet_records_totals", "service_total >= 0 AND medicine_total >= 0 AND total = service_total + medicine_total");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Description).HasMaxLength(1000).IsRequired();
        b.Property(x => x.InternalNote).HasMaxLength(1000);
        b.Property(x => x.NextCheckKind).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.CancelReason).HasMaxLength(300);
        b.HasIndex(x => new { x.VetUserId, x.RequestId }).IsUnique().HasDatabaseName("ux_vet_records_vet_request");
        b.HasIndex(x => new { x.VetUserId, x.PerformedAt });
        b.HasIndex(x => new { x.HouseholdId, x.PerformedAt });
        b.HasIndex(x => new { x.VetUserId, x.NextCheckDate }).HasFilter("next_check_date IS NOT NULL").HasDatabaseName("ix_vet_records_vet_next_check");
        b.HasIndex(x => new { x.VetUserId, x.CustomerId });
        b.HasOne<User>().WithMany().HasForeignKey(x => x.VetUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<VetCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetRecordLineConfiguration : IEntityTypeConfiguration<VetRecordLine>
{
    public void Configure(EntityTypeBuilder<VetRecordLine> b)
    {
        b.ToTable("vet_record_lines", t =>
        {
            t.HasCheckConstraint("ck_vet_record_lines_qty", "quantity > 0");
            t.HasCheckConstraint("ck_vet_record_lines_price", "unit_price >= 0 AND amount >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Unit).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Quantity).HasPrecision(12, 3);
        b.Property(x => x.UnitPrice).HasPrecision(18, 4);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasIndex(x => x.RecordId);
        b.HasOne<VetRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<VetPriceItem>().WithMany().HasForeignKey(x => x.PriceItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetRecordAnimalConfiguration : IEntityTypeConfiguration<VetRecordAnimal>
{
    public void Configure(EntityTypeBuilder<VetRecordAnimal> b)
    {
        b.ToTable("vet_record_animals");
        b.HasKey(x => new { x.RecordId, x.AnimalId });
        b.HasIndex(x => x.AnimalId);
        b.HasOne<VetRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Animal>().WithMany().HasForeignKey(x => x.AnimalId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetRecordRevisionConfiguration : IEntityTypeConfiguration<VetRecordRevision>
{
    public void Configure(EntityTypeBuilder<VetRecordRevision> b)
    {
        b.ToTable("vet_record_revisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.OldSnapshot).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.NewSnapshot).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.OldTotal).HasPrecision(18, 2);
        b.Property(x => x.NewTotal).HasPrecision(18, 2);
        b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
        b.HasIndex(x => new { x.RecordId, x.Revision }).IsUnique().HasDatabaseName("ux_vet_record_revisions_revision");
        b.HasOne<VetRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetPaymentConfiguration : IEntityTypeConfiguration<VetPayment>
{
    public void Configure(EntityTypeBuilder<VetPayment> b)
    {
        b.ToTable("vet_payments", t =>
        {
            t.HasCheckConstraint("ck_vet_payments_one_party", "(household_id IS NOT NULL)::int + (customer_id IS NOT NULL)::int = 1");
            t.HasCheckConstraint("ck_vet_payments_amount", "amount > 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Method).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.Note).HasMaxLength(300);
        b.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.CancelReason).HasMaxLength(300);
        b.HasIndex(x => new { x.VetUserId, x.RequestId }).IsUnique().HasDatabaseName("ux_vet_payments_vet_request");
        b.HasIndex(x => new { x.VetUserId, x.PaidAt });
        b.HasIndex(x => x.HouseholdId).HasFilter("household_id IS NOT NULL").HasDatabaseName("ix_vet_payments_household");
        b.HasIndex(x => x.CustomerId).HasFilter("customer_id IS NOT NULL").HasDatabaseName("ix_vet_payments_customer");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.VetUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<VetCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetPaymentAllocationConfiguration : IEntityTypeConfiguration<VetPaymentAllocation>
{
    public void Configure(EntityTypeBuilder<VetPaymentAllocation> b)
    {
        b.ToTable("vet_payment_allocations", t => t.HasCheckConstraint("ck_vet_payment_allocations_amount", "amount > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasIndex(x => new { x.PaymentId, x.RecordId }).IsUnique().HasDatabaseName("ux_vet_payment_allocations_pair");
        b.HasIndex(x => x.RecordId);
        b.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<VetRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetReminderConfiguration : IEntityTypeConfiguration<VetReminder>
{
    public void Configure(EntityTypeBuilder<VetReminder> b)
    {
        b.ToTable("vet_reminders");
        b.HasKey(x => x.Id);
        b.Property(x => x.CheckKind).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.RecordId).IsUnique().HasDatabaseName("ux_vet_reminders_record");
        b.HasIndex(x => x.SendAt).HasFilter("sent_at IS NULL AND cancelled_at IS NULL").HasDatabaseName("ix_vet_reminders_due");
        b.HasOne<VetRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VetAnimalNoteConfiguration : IEntityTypeConfiguration<VetAnimalNote>
{
    public void Configure(EntityTypeBuilder<VetAnimalNote> b)
    {
        b.ToTable("vet_animal_notes");
        b.HasKey(x => new { x.AnimalId, x.VetUserId });
        b.Property(x => x.Notes).HasMaxLength(500).IsRequired();
        b.HasOne<Animal>().WithMany().HasForeignKey(x => x.AnimalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.VetUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
