using Microsoft.EntityFrameworkCore;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Notifications;

/// <summary>The notifications settings page: type × channel matrix, quiet hours, sound, weekly digest.</summary>
public interface INotificationSettingsService
{
    Task<NotificationSettingsDto> GetAsync(Guid userId, CancellationToken ct);
    Task<NotificationSettingsDto> UpdateAsync(Guid userId, UpdateNotificationSettingsRequest request, CancellationToken ct);
}

public sealed class NotificationSettingsService(IApplicationDbContext db, TimeProvider clock) : INotificationSettingsService
{
    private static readonly NotificationChannel[] AllChannels =
        [NotificationChannel.InApp, NotificationChannel.Push, NotificationChannel.Email, NotificationChannel.Sms];

    public async Task<NotificationSettingsDto> GetAsync(Guid userId, CancellationToken ct)
    {
        var overrides = await db.NotificationPreferences.AsNoTracking()
            .Where(p => p.UserId == userId)
            .ToDictionaryAsync(p => (p.Type, p.Channel), p => p.Enabled, ct);
        var settings = await db.UserNotificationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct);
        var contact = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { HasEmail = u.Email != null, HasPhone = u.PhoneNumber != null && u.PhoneNumberConfirmed })
            .FirstAsync(ct);
        var devices = await db.PushSubscriptions.CountAsync(s => s.UserId == userId, ct);

        return new NotificationSettingsDto
        {
            Types = NotificationMatrix.ConfigurableTypes.Select(type => new NotificationTypeSettingDto(type,
                AllChannels.Select(channel => new ChannelSettingDto(
                    channel,
                    NotificationMatrix.IsEnabled(type, channel, overrides),
                    NotificationMatrix.IsEnabledByDefault(type, channel),
                    Locked: channel == NotificationChannel.InApp)).ToList())).ToList(),
            QuietHoursEnabled = settings?.QuietHoursEnabled ?? false,
            QuietHoursStart = settings?.QuietHoursStart?.ToString("HH:mm"),
            QuietHoursEnd = settings?.QuietHoursEnd?.ToString("HH:mm"),
            TimeZone = settings?.TimeZone ?? QuietHours.DefaultTimeZone,
            SoundEnabled = settings?.SoundEnabled ?? true,
            WeeklyDigestEnabled = settings?.WeeklyDigestEnabled ?? false,
            HasEmail = contact.HasEmail,
            HasPhone = contact.HasPhone,
            PushDevices = devices
        };
    }

    public async Task<NotificationSettingsDto> UpdateAsync(Guid userId, UpdateNotificationSettingsRequest request, CancellationToken ct)
    {
        if (request.Preferences is { Count: > 0 } preferences)
        {
            var existing = await db.NotificationPreferences.Where(p => p.UserId == userId).ToListAsync(ct);
            // Last value wins when the same cell is sent twice.
            foreach (var update in preferences.GroupBy(p => (p.Type, p.Channel)).Select(g => g.Last()))
            {
                if (update.Channel == NotificationChannel.InApp || !NotificationMatrix.IsConfigurable(update.Type)) continue;

                var row = existing.FirstOrDefault(p => p.Type == update.Type && p.Channel == update.Channel);
                var isDefault = update.Enabled == NotificationMatrix.IsEnabledByDefault(update.Type, update.Channel);
                if (isDefault)
                {
                    // Back to the default: no row, so a future change of the default applies to this user too.
                    if (row is not null) db.NotificationPreferences.Remove(row);
                }
                else if (row is null)
                {
                    db.NotificationPreferences.Add(new NotificationPreference
                    {
                        UserId = userId, Type = update.Type, Channel = update.Channel, Enabled = update.Enabled
                    });
                }
                else
                {
                    row.Enabled = update.Enabled;
                }
            }
        }

        var settings = await db.UserNotificationSettings.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (settings is null)
        {
            settings = new UserNotificationSettings { UserId = userId };
            db.UserNotificationSettings.Add(settings);
        }

        UpdateNotificationSettingsRequestValidator.TryParseTime(request.QuietHoursStart, out var start);
        UpdateNotificationSettingsRequestValidator.TryParseTime(request.QuietHoursEnd, out var end);
        var hasTimes = UpdateNotificationSettingsRequestValidator.BeTime(request.QuietHoursStart) &&
                       UpdateNotificationSettingsRequestValidator.BeTime(request.QuietHoursEnd);

        settings.QuietHoursEnabled = request.QuietHoursEnabled && hasTimes;
        settings.QuietHoursStart = hasTimes ? start : null;
        settings.QuietHoursEnd = hasTimes ? end : null;
        if (QuietHours.IsValidTimeZone(request.TimeZone)) settings.TimeZone = request.TimeZone!;
        settings.SoundEnabled = request.SoundEnabled;
        settings.WeeklyDigestEnabled = request.WeeklyDigestEnabled;
        settings.UpdatedAt = clock.GetUtcNow().UtcDateTime;

        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, ct);
    }
}
