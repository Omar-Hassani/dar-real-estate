using FluentValidation;
using Mapster;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Mapping;
using RealEstate.Application.Common.Notifications;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Features.Alerts;
using RealEstate.Application.Features.Admin;
using RealEstate.Application.Features.Agencies;
using RealEstate.Application.Features.Auth;
using RealEstate.Application.Features.Chat;
using RealEstate.Application.Features.ExchangeRates;
using RealEstate.Application.Features.Favorites;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Locations;
using RealEstate.Application.Features.Lookups;
using RealEstate.Application.Features.Media;
using RealEstate.Application.Features.Notifications;
using RealEstate.Application.Features.Reports;
using RealEstate.Application.Features.SavedSearches;
using RealEstate.Application.Features.Search;
using RealEstate.Application.Features.Users;

namespace RealEstate.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ListingOptions>().Bind(configuration.GetSection(ListingOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SearchOptions>().Bind(configuration.GetSection(SearchOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SiteOptions>().Bind(configuration.GetSection(SiteOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AlertOptions>().Bind(configuration.GetSection(AlertOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<WebPushOptions>().Bind(configuration.GetSection(WebPushOptions.SectionName));
        services.AddOptions<ChatOptions>().Bind(configuration.GetSection(ChatOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();

        // Validators: discovered from this assembly; executed automatically by the API's validation filter.
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        MappingConfig.Register(TypeAdapterConfig.GlobalSettings);
        services.AddSingleton(TypeAdapterConfig.GlobalSettings);

        services.AddSingleton<IBilingualTextProvider, BilingualTextProvider>();
        // Notifications: added inside the caller's unit of work (writer + outbox), dispatched after a successful save.
        services.AddScoped<NotificationOutbox>();
        services.AddScoped<INotificationWriter, NotificationWriter>();
        services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationSettingsService, NotificationSettingsService>();
        services.AddScoped<INotificationDeliveryService, NotificationDeliveryService>();
        services.AddSingleton<INotificationEmailRenderer, NotificationEmailRenderer>();
        services.AddScoped<IPushSubscriptionService, PushSubscriptionService>();

        // Alert jobs (run by the background job server; plain services so they are testable without it).
        services.AddScoped<ISavedSearchAlertService, SavedSearchAlertService>();
        services.AddScoped<IPriceDropAlertService, PriceDropAlertService>();
        services.AddScoped<IListingLifecycleService, ListingLifecycleService>();
        services.AddScoped<IWeeklyDigestService, WeeklyDigestService>();

        // Feature services (one per feature, scoped = one per request)
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IAgencyService, AgencyService>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<ILookupService, LookupService>();
        services.AddScoped<IExchangeRateQueryService, ExchangeRateQueryService>();
        services.AddScoped<IListingService, ListingService>();
        services.AddScoped<IMediaService, MediaService>();
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IFavoriteService, FavoriteService>();
        services.AddScoped<ISavedSearchService, SavedSearchService>();
        services.AddScoped<IReportService, ReportService>();

        // Chat: the filter and the throttle are stateless / process-wide, the services are per request or hub invocation.
        services.AddSingleton<IChatContentFilter, ChatContentFilter>();
        services.AddSingleton<IChatThrottle, ChatThrottle>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IPresenceService, PresenceService>();
        services.AddScoped<IUserBlockService, UserBlockService>();

        services.AddScoped<IAdminModerationService, AdminModerationService>();
        services.AddScoped<IAdminUserService, AdminUserService>();
        services.AddScoped<IAdminAgencyService, AdminAgencyService>();
        services.AddScoped<IAdminExchangeRateService, AdminExchangeRateService>();
        services.AddScoped<IAdminStatsService, AdminStatsService>();
        services.AddScoped<IAdminAuditService, AdminAuditService>();
        services.AddScoped<RealEstate.Application.Features.Contact.IContactService, RealEstate.Application.Features.Contact.ContactService>();
        services.AddScoped<RealEstate.Application.Features.Seo.ISitemapService, RealEstate.Application.Features.Seo.SitemapService>();

        return services;
    }
}
