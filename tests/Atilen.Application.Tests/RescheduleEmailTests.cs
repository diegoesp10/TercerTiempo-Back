using Atilen.Application.Reschedules;
using Atilen.Domain.Matches;
using Atilen.Domain.Reschedules;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Tests;

// El acuerdo de cambio de horario que sale hacia la federación: los hechos del partido y de quién lo acordó, con las
// respuestas a los dos clubes; nunca lo que se han escrito los clubes entre ellos.
public class RescheduleEmailTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private static (EmailMessageParts Parts, MatchReschedule Reschedule) Agreement(string? federationName = "Comité de Competición")
    {
        var home = Team.Create("CD Vallobín", "VAL", null);
        var away = Team.Create("UD Llanera", "LLA", null);
        var match = Match.Schedule(Guid.NewGuid(), 12, home.Id, away.Id, new DateTimeOffset(2026, 12, 13, 16, 0, 0, TimeSpan.Zero), "La Florida", null);
        var homeClub = new RescheduleActor(home.Id, Guid.NewGuid(), null, Guid.NewGuid(), "CD Vallobín");
        var awayCoach = new RescheduleActor(away.Id, null, Guid.NewGuid(), Guid.NewGuid(), "Nel Suárez", StaffRole.Delegate);

        var reschedule = MatchReschedule.Open(match, homeClub, new DateTimeOffset(2026, 12, 14, 11, 30, 0, TimeSpan.Zero), "Tenemos cinco lesionados", Now);
        reschedule.Say(awayCoach, "Mensaje privado entre los clubes", Now.AddMinutes(5));
        reschedule.Accept(awayCoach, reschedule.CurrentProposal!.Id, Now.AddHours(1));

        var contact = FederationContact.Create(Guid.NewGuid(), "competicion@federacion.test", federationName, Now);
        var federation = new RescheduleFederation(null, null, contact);
        var teamMap = new Dictionary<Guid, Team> { [home.Id] = home, [away.Id] = away };
        string[] replyTo = ["club@vallobin.test", "club@llanera.test"];

        var email = RescheduleEmails.Agreement(reschedule, match, teamMap, federation, contact, replyTo);
        var copy = RescheduleEmails.Copy(email, "club@vallobin.test", contact.Email);
        return (new EmailMessageParts(email.To, email.Subject, email.Text, email.Html, email.ReplyTo, copy.To, copy.Subject, copy.Text, copy.Html, copy.ReplyTo), reschedule);
    }

    private sealed record EmailMessageParts(
        string To, string Subject, string Text, string Html, IReadOnlyList<string>? ReplyTo,
        string CopyTo, string CopySubject, string CopyText, string CopyHtml, IReadOnlyList<string>? CopyReplyTo);

    [Fact]
    public void The_federation_gets_the_facts_and_answers_reach_both_clubs()
    {
        var (mail, _) = Agreement();

        Assert.Equal("competicion@federacion.test", mail.To);
        Assert.Equal(["club@vallobin.test", "club@llanera.test"], mail.ReplyTo);
        Assert.Contains("CD Vallobín - UD Llanera", mail.Subject);
        Assert.Contains("jornada 12", mail.Subject);
        Assert.Contains("A la atención de: Comité de Competición", mail.Text);
        Assert.Contains("Campo: La Florida", mail.Text);
        // Hora de España: las 16:00 UTC del 13 de diciembre son las 17:00; las 11:30 UTC del 14, las 12:30.
        Assert.Contains("Fecha y hora actuales: domingo 13 de diciembre a las 17:00", mail.Text);
        Assert.Contains("Fecha y hora acordadas: lunes 14 de diciembre a las 12:30", mail.Text);
        Assert.Contains("Lo propuso: CD Vallobín: la cuenta del club, el ", mail.Text);
        Assert.Contains("Lo aceptó: UD Llanera: Nel Suárez, delegado", mail.Text);
    }

    [Fact]
    public void Messages_between_the_clubs_never_go_to_the_federation()
    {
        var (mail, _) = Agreement();

        Assert.DoesNotContain("lesionados", mail.Text);
        Assert.DoesNotContain("lesionados", mail.Html);
        Assert.DoesNotContain("Mensaje privado", mail.Text);
        Assert.DoesNotContain("Mensaje privado", mail.Html);
        Assert.DoesNotContain("Mensaje privado", mail.CopyText);
    }

    [Fact]
    public void Each_club_gets_a_copy_that_says_so_without_replying_to_itself()
    {
        var (mail, _) = Agreement(federationName: null);

        Assert.Equal("club@vallobin.test", mail.CopyTo);
        Assert.StartsWith("Copia · ", mail.CopySubject);
        Assert.Contains("competicion@federacion.test", mail.CopyText);
        // En el HTML, el aviso de que es una copia va arriba, antes del título.
        var note = mail.CopyHtml.IndexOf("Copia del acuerdo", StringComparison.Ordinal);
        Assert.InRange(note, 0, mail.CopyHtml.IndexOf("<h1", StringComparison.Ordinal));
        Assert.DoesNotContain("Copia del acuerdo", mail.Html);
        Assert.Null(mail.CopyReplyTo);
        Assert.Contains("A la atención de: Federación", mail.Text);
    }
}
