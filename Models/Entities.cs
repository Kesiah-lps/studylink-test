namespace StudyLink.Models;

// =========================================================
//  Entités = tables de la base de données.
//  Chaque classe devient une table, chaque propriété une colonne.
//  Pour adapter au schéma de la BDD, c'est ici (et dans
//  Data/StudyLinkContext.cs pour les noms de tables/colonnes).
// =========================================================

/// <summary>Un étudiant inscrit.</summary>
public class User
{
    public int Id { get; set; }
    public string Prenom { get; set; } = "";
    public string Nom { get; set; } = "";
    public string Email { get; set; } = "";          // unique, @ensc.fr
    public string PasswordHash { get; set; } = "";   // jamais le mot de passe en clair
    public string Annee { get; set; } = "";          // "1A", "2A", "3A"
    public string Genre { get; set; } = "";          // "f", "m" ou ""
    public string Bio { get; set; } = "";
    public DateTime CreatedAt { get; set; }

    public List<UserSubject> Subjects { get; set; } = new();
}

/// <summary>Matière dans laquelle un étudiant peut aider (Kind = "aide") ou a besoin d'aide (Kind = "besoin").</summary>
public class UserSubject
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string Kind { get; set; } = "aide";
    public string Matiere { get; set; } = "";
}

/// <summary>
/// Un créneau : soit un cours proposé (Type = "offre"), soit une demande d'aide (Type = "demande").
/// Statut : "ouvert" → "reserve" → "termine", ou "annule".
/// </summary>
public class Slot
{
    public int Id { get; set; }
    public string Type { get; set; } = "offre";
    public int AuteurId { get; set; }
    public User? Auteur { get; set; }
    public string Matiere { get; set; } = "";
    public string Annee { get; set; } = "";
    public DateOnly Date { get; set; }
    public TimeOnly Debut { get; set; }
    public TimeOnly Fin { get; set; }
    public string Lieu { get; set; } = "";
    public string Details { get; set; } = "";
    public int? ReservedById { get; set; }
    public User? ReservedBy { get; set; }
    public string Statut { get; set; } = "ouvert";
    public DateTime CreatedAt { get; set; }
    public int? Rating { get; set; }                 // 1 à 5, donnée par l'étudiant aidé
    public string Feedback { get; set; } = "";
    public int? ValidatedById { get; set; }

    // Règles métier utilisées par l'API
    public int? HelperId => Type == "offre" ? AuteurId : ReservedById;
    public int? LearnerId => Type == "offre" ? ReservedById : AuteurId;
    public DateTime Start => Date.ToDateTime(Debut);
    public DateTime End => Date.ToDateTime(Fin);
}

/// <summary>Conversation privée entre deux étudiants.</summary>
public class Conversation
{
    public int Id { get; set; }
    public List<ConversationParticipant> Participants { get; set; } = new();
    public List<Message> Messages { get; set; } = new();
}

public class ConversationParticipant
{
    public int ConversationId { get; set; }
    public Conversation? Conversation { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTime? LastReadAt { get; set; }
}

public class Message
{
    public int Id { get; set; }
    public int ConversationId { get; set; }
    public Conversation? Conversation { get; set; }
    public int? FromUserId { get; set; }             // null = message automatique ("système")
    public string Text { get; set; } = "";
    public DateTime At { get; set; }
}

public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string Text { get; set; } = "";
    public string Link { get; set; } = "";
    public DateTime At { get; set; }
    public bool Read { get; set; }
}
