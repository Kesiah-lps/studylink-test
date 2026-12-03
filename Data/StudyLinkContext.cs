using Microsoft.EntityFrameworkCore;
using StudyLink.Models;

namespace StudyLink.Data;

/// <summary>
/// Point d'entrée vers la base de données (Entity Framework Core).
/// Le moteur (SQLite, SQL Server, PostgreSQL, MySQL) est choisi dans Program.cs
/// à partir de appsettings.json : ce fichier ne dépend d'aucun moteur.
/// </summary>
public class StudyLinkContext : DbContext
{
    public StudyLinkContext(DbContextOptions<StudyLinkContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<UserSubject> UserSubjects => Set<UserSubject>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationParticipant> ConversationParticipants => Set<ConversationParticipant>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.Email).HasMaxLength(200);
            e.Property(u => u.Prenom).HasMaxLength(100);
            e.Property(u => u.Nom).HasMaxLength(100);
            e.Property(u => u.PasswordHash).HasMaxLength(200);
            e.Property(u => u.Annee).HasMaxLength(10);
            e.Property(u => u.Genre).HasMaxLength(10);
            e.Property(u => u.Bio).HasMaxLength(1000);
        });

        b.Entity<UserSubject>(e =>
        {
            e.Property(s => s.Kind).HasMaxLength(10);
            e.Property(s => s.Matiere).HasMaxLength(100);
            e.HasOne(s => s.User).WithMany(u => u.Subjects).HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Slot>(e =>
        {
            e.Property(s => s.Type).HasMaxLength(10);
            e.Property(s => s.Matiere).HasMaxLength(100);
            e.Property(s => s.Annee).HasMaxLength(10);
            e.Property(s => s.Lieu).HasMaxLength(100);
            e.Property(s => s.Details).HasMaxLength(2000);
            e.Property(s => s.Statut).HasMaxLength(10);
            e.Property(s => s.Feedback).HasMaxLength(1000);
            e.HasOne(s => s.Auteur).WithMany().HasForeignKey(s => s.AuteurId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(s => s.ReservedBy).WithMany().HasForeignKey(s => s.ReservedById).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(s => new { s.Statut, s.Date });
        });

        b.Entity<ConversationParticipant>(e =>
        {
            e.HasKey(p => new { p.ConversationId, p.UserId });
            e.HasOne(p => p.Conversation).WithMany(c => c.Participants).HasForeignKey(p => p.ConversationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Message>(e =>
        {
            e.Property(m => m.Text).HasMaxLength(4000);
            e.HasOne(m => m.Conversation).WithMany(c => c.Messages).HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Notification>(e =>
        {
            e.Property(n => n.Text).HasMaxLength(500);
            e.Property(n => n.Link).HasMaxLength(200);
            e.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(n => n.UserId);
        });
    }
}
