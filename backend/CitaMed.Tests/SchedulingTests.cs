using CitaMed.Application;
using CitaMed.Domain;
using FluentAssertions;

namespace CitaMed.Tests;

public sealed class SchedulingTests
{
    [Fact]
    public void SlotsSkipBreakRestartAfterBreakAndFlagAnyOverlap()
    {
        var start = new TimeOnly(8, 0);
        var work = new DoctorSchedule(Guid.NewGuid(), Guid.NewGuid(), DayOfWeek.Monday,
            new TimeRange(start, new TimeOnly(12, 0)), new TimeRange(new TimeOnly(9, 0), new TimeOnly(9, 45)));
        var occupied = new TimeRange(new TimeOnly(8, 15), new TimeOnly(8, 30));

        var slots = SlotGenerator.Generate([work], 30, [occupied]);

        slots.Select(x => (x.StartTime.ToString("HH:mm"), x.IsAvailable)).Should().Equal(
            ("08:00", false), ("08:30", true), ("09:45", true), ("10:15", true), ("10:45", true), ("11:15", true));
    }

    [Fact]
    public void SlotsAreEmptyWhenClosedAndExcludePartialSlotAtEnd()
    {
        SlotGenerator.Generate([], 30, []).Should().BeEmpty();
        var work = new DoctorSchedule(Guid.NewGuid(), Guid.NewGuid(), DayOfWeek.Monday,
            new TimeRange(new TimeOnly(8, 0), new TimeOnly(8, 20)), null);
        SlotGenerator.Generate([work], 30, []).Should().BeEmpty();
    }

    [Fact]
    public void AppointmentRequiresOrderAndRecordsClinicalTimestamps()
    {
        var appointment = Appointment();
        var now = DateTimeOffset.Parse("2026-07-04T06:10:00Z");

        appointment.Invoking(x => x.StartConsultation(now)).Should().Throw<DomainRuleException>();
        appointment.Confirm();
        appointment.Invoking(x => x.Complete(now)).Should().Throw<DomainRuleException>();
        appointment.CheckIn(now);
        appointment.StartConsultation(now.AddMinutes(5));
        appointment.Complete(now.AddMinutes(20));

        appointment.Status.Should().Be(AppointmentStatus.Completed);
        appointment.CheckedInAt.Should().Be(now);
        appointment.StartedAt.Should().Be(now.AddMinutes(5));
        appointment.CompletedAt.Should().Be(now.AddMinutes(20));
        appointment.Invoking(x => x.Cancel("Otro motivo")).Should().Throw<DomainRuleException>();
        appointment.Invoking(x => x.Reschedule(x.AppointmentDate.AddDays(1),
            new TimeRange(x.StartTime, x.EndTime))).Should().Throw<DomainRuleException>();
    }

    [Theory]
    [InlineData(true, AppointmentStatus.Cancelled)]
    [InlineData(false, AppointmentStatus.NoShow)]
    public void CancelledAndNoShowAreTerminal(bool cancel, AppointmentStatus expected)
    {
        var appointment = Appointment();
        appointment.Confirm();
        if (cancel)
            appointment.Cancel("El paciente avisó.");
        else
            appointment.MarkNoShow();

        appointment.Status.Should().Be(expected);
        appointment.Invoking(x => x.CheckIn(DateTimeOffset.UtcNow)).Should().Throw<DomainRuleException>();
    }

    [Fact]
    public void CashDayUsesMexicoCityInsteadOfUtc()
    {
        var july = ClinicClock.StartOfDay(new DateOnly(2026, 7, 4));
        var january = ClinicClock.StartOfDay(new DateOnly(2026, 1, 4));
        july.Should().Be(DateTimeOffset.Parse("2026-07-04T06:00:00Z"));
        january.Should().Be(DateTimeOffset.Parse("2026-01-04T06:00:00Z"));
    }

    private static Appointment Appointment() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        new DateOnly(2026, 7, 4), new TimeRange(new TimeOnly(8, 0), new TimeOnly(8, 30)), null);
}
