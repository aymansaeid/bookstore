using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Auditing;
using BookStore.Application.Abstractions.Auth;
using BookStore.Application.Abstractions.Emails;
using BookStore.Application.Abstractions.Payments;
using BookStore.Application.Abstractions.Queries;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Abstractions.Reviews.Queries;
using BookStore.Application.Abstractions.Storage;
using BookStore.Application.Assistant;
using BookStore.Application.Books.MachineTranslation;
using BookStore.Application.Currencies;
using BookStore.Domain.Currencies;
using BookStore.Infrastructure.Currencies;
using BookStore.Application.Payments;
using BookStore.Infrastructure.Assistant;
using BookStore.Infrastructure.Auth;
using BookStore.Application.Books.Import;
using BookStore.Infrastructure.Caching;
using BookStore.Infrastructure.Import;
using BookStore.Infrastructure.Emails;
using BookStore.Infrastructure.Health;
using BookStore.Infrastructure.Inventory;
using BookStore.Infrastructure.Outbox;
using BookStore.Infrastructure.Payments;
using Microsoft.Extensions.Options;

// using BookStore.Infrastructure.Payments;
using BookStore.Infrastructure.Persistence;
using BookStore.Infrastructure.Persistence.Assistant;
using BookStore.Infrastructure.Persistence.Auditing;
using BookStore.Infrastructure.Persistence.Interceptors;
using BookStore.Infrastructure.Persistence.Payments;
using BookStore.Infrastructure.Persistence.Queries;
using BookStore.Infrastructure.Persistence.Repositories;
using BookStore.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Text.RegularExpressions;

namespace BookStore.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        //Stripe.StripeConfiguration.ApiKey = configuration["Stripe:SecretKey"];

        services.AddSingleton<DomainEventsToOutboxInterceptor>();
        services.AddSingleton<CatalogCache>();
        services.AddSingleton<CatalogCacheInvalidator>();
        services.AddSingleton<FullTextSupport>();

        services.AddDbContext<BookStoreDbContext>((sp, options) =>
        {
            options.UseSqlServer(configuration.GetConnectionString("BookStoreDb"), sql =>
                sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));

            options.AddInterceptors(
                sp.GetRequiredService<DomainEventsToOutboxInterceptor>(),
                sp.GetRequiredService<CatalogCacheInvalidator>());
        });

        services.AddScoped<IBookRepository, BookRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<ICouponRepository, CouponRepository>();
        services.AddScoped<IShippingZoneRepository, ShippingZoneRepository>();
        services.AddScoped<IAdminUserRepository, AdminUserRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        //services.AddScoped<IPaymentGateway, StripePaymentGateway>();

        services.AddScoped<IOrderQueries, OrderQueries>();

        services.AddOptions<JwtOptions>()
    .Bind(configuration.GetSection(JwtOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Issuer) && !string.IsNullOrWhiteSpace(o.Audience),
        "Jwt:Issuer and Jwt:Audience are required.")
    .Validate(o => Encoding.UTF8.GetByteCount(o.SigningKey ?? string.Empty) >= 32,
        "Jwt:SigningKey must be at least 32 bytes. Set it with dotnet user-secrets.")
    .Validate(o => o.ExpiryMinutes is > 0 and <= 1440,
        "Jwt:ExpiryMinutes must be between 1 and 1440.")
    // Fail at startup, not on the first login attempt at 2am.
    .ValidateOnStart();

        switch (configuration.GetValue<FileStorageProvider>("FileStorage:Provider"))
        {
            case FileStorageProvider.R2:
                services.AddOptions<R2StorageOptions>()
                    .Bind(configuration.GetSection(R2StorageOptions.SectionName))
                    .Validate(o => o.IsComplete,
                        "FileStorage:Provider is R2, so R2:AccountId, R2:Bucket, R2:AccessKeyId, R2:SecretAccessKey and " +
                        "R2:PublicBaseUrl (https://…) are all required.")
                    .ValidateOnStart();
                services.AddSingleton<IFileStorage, R2FileStorage>();
                break;

            default:
                services.Configure<LocalFileStorageOptions>(configuration.GetSection(LocalFileStorageOptions.SectionName));
                services.AddSingleton<IFileStorage, LocalFileStorage>();
                break;
        }

        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();

        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));

        var emailProvider = configuration.GetSection(EmailOptions.SectionName)
            .GetValue<EmailProvider>(nameof(EmailOptions.Provider));

        if (emailProvider == EmailProvider.Smtp)
            services.AddScoped<IEmailSender, SmtpEmailSender>();
        else
            services.AddScoped<IEmailSender, LoggingEmailSender>();

        services.AddHostedService<OutboxProcessor>();

        services.AddOptions<CustomerJwtOptions>()
    .Bind(configuration.GetSection(CustomerJwtOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Issuer) && !string.IsNullOrWhiteSpace(o.Audience),
        "CustomerJwt:Issuer and CustomerJwt:Audience are required.")
    .Validate(o => Encoding.UTF8.GetByteCount(o.SigningKey ?? string.Empty) >= 32,
        "CustomerJwt:SigningKey must be at least 32 bytes.")
    .ValidateOnStart();

        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<ISecurityTokenRepository, SecurityTokenRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();

        services.AddSingleton<ITokenHasher, TokenHasher>();
        services.AddSingleton<ICustomerTokenGenerator, CustomerTokenGenerator>();

        services.AddScoped<IStockNotificationRepository, StockNotificationRepository>();
        services.AddScoped<IWishlistRepository, WishlistRepository>();

        services.AddScoped<IReviewRepository, ReviewRepository>();
        services.AddScoped<IReviewQueries, ReviewQueries>();

        services.AddScoped<IStockMovementRepository, StockMovementRepository>();
        services.AddScoped<IReportingQueries, ReportingQueries>();

        // One instance serves both interfaces within a request, so the pending
        // entry recorded by the behavior is the same one DiscardPending sees.
        services.AddScoped<EfAuditLog>();
        services.AddScoped<IAuditLog>(sp => sp.GetRequiredService<EfAuditLog>());
        services.AddScoped<IAuditLogQueries>(sp => sp.GetRequiredService<EfAuditLog>());

        services.Configure<LowStockMonitorOptions>(configuration.GetSection(LowStockMonitorOptions.SectionName));
        services.AddHostedService<LowStockMonitor>();

        services.AddOptions<PaymentOptions>()
    .Bind(configuration.GetSection(PaymentOptions.SectionName))
    .Validate(o => o.CheckoutSessionMinutes is >= 30 and <= 1440,
        "Payments:CheckoutSessionMinutes must be between 30 and 1440 (gateway limits).")
    .Validate(o => !string.IsNullOrWhiteSpace(o.CurrentTermsVersion),
        "Payments:CurrentTermsVersion is required.")
    .ValidateOnStart();

        services.AddOptions<PaymentMethodOptions>()
            .Bind(configuration.GetSection(PaymentMethodOptions.SectionName))
            .Validate(o => o.CardEnabled || o.BankTransferEnabled || o.CashOnDeliveryEnabled,
                "PaymentMethods: switch on at least one payment method.")
            .Validate(o => o.TransferHoldHours is >= 1 and <= 168,
                "PaymentMethods:TransferHoldHours must be between 1 and 168.")
            .Validate(o => !o.BankTransferEnabled || o.BankAccounts.Values.Any(a => !string.IsNullOrWhiteSpace(a.Iban)),
                "PaymentMethods:BankAccounts needs at least one IBAN while bank transfer is on.")
            .Validate(o => o.BankAccounts.Keys.All(k => CurrencyCodes.TryNormalize(k, out _)),
                "PaymentMethods:BankAccounts keys must be USD or TRY.")
            .Validate(o => string.IsNullOrWhiteSpace(o.WhatsAppNumber) || Regex.IsMatch(o.WhatsAppNumber.Trim(), @"^\d{10,15}$"),
                "PaymentMethods:WhatsAppNumber: digits only, with the country code (905551234567).")
            .ValidateOnStart();

        services.AddScoped<IProcessedPaymentEventStore, ProcessedPaymentEventStore>();

        var paymentProvider = configuration.GetSection(PaymentOptions.SectionName)
            .GetValue<PaymentProvider>(nameof(PaymentOptions.Provider));

        switch (paymentProvider)
        {
            case PaymentProvider.Mock:
                services.AddSingleton<MockPaymentState>();
                services.AddScoped<IPaymentGateway, MockPaymentGateway>();
                break;

            case PaymentProvider.Stripe:
                // Fail loudly rather than silently falling back to the mock.
                throw new InvalidOperationException(
                    "The Stripe payment provider isn't implemented yet. Use 'Mock' in Development.");

            case PaymentProvider.None:
                services.AddScoped<IPaymentGateway, DisabledPaymentGateway>();
                break;
        }

        var cardEnabled = configuration.GetSection(PaymentMethodOptions.SectionName)
            .GetValue<bool>(nameof(PaymentMethodOptions.CardEnabled));
        if (paymentProvider == PaymentProvider.None && cardEnabled)
            throw new InvalidOperationException("PaymentMethods:CardEnabled is true but Payments:Provider is None.");

        services.Configure<CheckoutSweepOptions>(configuration.GetSection(CheckoutSweepOptions.SectionName));
        services.AddSingleton<CheckoutSweepRunner>();
        services.AddHostedService<CheckoutSweeper>();

        services.AddScoped<IReturnRequestRepository, ReturnRequestRepository>();
        services.AddScoped<IReturnQueries, ReturnQueries>();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<BackgroundJobHeartbeat>();

        services.AddHealthChecks()
            // CanConnect against SQL Server: the only check whose failure means
            // this instance genuinely can't serve customers.
            .AddDbContextCheck<BookStoreDbContext>("database", tags: ["ready"])
            .AddCheck<OutboxHealthCheck>("outbox", tags: ["ready"])
            .AddCheck<BackgroundJobsHealthCheck>("background-jobs", tags: ["ready"]);

        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IMuhaqqiqRepository, MuhaqqiqRepository>();
        services.AddScoped<CatalogQueries>();
        services.AddScoped<ICatalogQueries, CachedCatalogQueries>();
        services.AddScoped<CatalogSearch>();
        services.AddScoped<ICatalogSearch, CachedCatalogSearch>();
        services.AddScoped<ISitemapQueries, SitemapQueries>();
        services.AddSingleton<IBookSpreadsheet, ClosedXmlBookSpreadsheet>();

        services.AddSingleton<IImageProcessor, ImageSharpProcessor>();

        services.AddScoped<ILegalDocumentRepository, LegalDocumentRepository>();
        services.AddScoped<IOrderLegalRecordRepository, OrderLegalRecordRepository>();

        services.AddMemoryCache();
        services.AddScoped<ILibraryEntryRepository, LibraryEntryRepository>();
        services.AddScoped<IStoreStatsQueries, StoreStatsQueries>();

        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IMuhaqqiqFollowRepository, MuhaqqiqFollowRepository>();

        services.AddScoped<IReadingPathRepository, ReadingPathRepository>();
        services.AddScoped<IPathEnrollmentRepository, PathEnrollmentRepository>();

        services.AddScoped<ILoyaltyRepository, LoyaltyRepository>();

        services.AddScoped<IAdminCustomerQueries, AdminCustomerQueries>();

        services.AddScoped<IAdminInsightQueries, AdminInsightQueries>();


        services.AddOptions<AssistantOptions>()
    .Bind(configuration.GetSection(AssistantOptions.SectionName))
    .Validate(o => o.MonthlyBudgetUsd is >= 0 and <= 1000, "Assistant:MonthlyBudgetUsd must be between 0 and 1000.")
    .Validate(o => o.MaxOutputTokens is >= 256 and <= 8000, "Assistant:MaxOutputTokens must be between 256 and 8000.")
    .Validate(o => o.MaxToolRounds is >= 1 and <= 8, "Assistant:MaxToolRounds must be between 1 and 8.")
    .Validate(o => o.HistoryTurns is >= 0 and <= 20, "Assistant:HistoryTurns must be between 0 and 20.")
    .Validate(o => o.IpHashSalt.Length >= 16 && o.IpHashSalt != "change-me",
        "Assistant:IpHashSalt must be a random text of at least 16 characters.")
    .Validate(o => o.Provider != AiProviderKind.Claude || !string.IsNullOrWhiteSpace(o.Claude.ApiKey),
        "Assistant:Claude:ApiKey is required. Set it with: dotnet user-secrets set \"Assistant:Claude:ApiKey\" \"sk-ant-...\"")
    .ValidateOnStart();

        services.AddScoped<IAiConversationRepository, AiConversationRepository>();
        services.AddScoped<IAssistantUsageQueries, AssistantUsageQueries>();

        services.AddOptions<MachineTranslationOptions>()
            .Bind(configuration.GetSection(MachineTranslationOptions.SectionName))
            .Validate(o => o.MonthlyBudgetUsd is >= 0 and <= 1000, "MachineTranslation:MonthlyBudgetUsd must be between 0 and 1000.")
            .Validate(o => o.MaxOutputTokens is >= 1024 and <= 16000, "MachineTranslation:MaxOutputTokens must be between 1024 and 16000.")
            .Validate(o => o.WorkerIdleSeconds is >= 5 and <= 3600, "MachineTranslation:WorkerIdleSeconds must be between 5 and 3600.")
            .Validate(o => o.WorkerDelayMilliseconds is >= 0 and <= 60000, "MachineTranslation:WorkerDelayMilliseconds must be between 0 and 60000.")
            .Validate(o => o.BulkApplyMax is >= 1 and <= 1000, "MachineTranslation:BulkApplyMax must be between 1 and 1000.")
            .ValidateOnStart();

        services.AddScoped<IAiUsageLedger, AiUsageLedger>();
        services.AddScoped<IBookTranslationDraftRepository, BookTranslationDraftRepository>();
        services.AddScoped<IBookTranslationDraftQueries, BookTranslationDraftQueries>();
        services.AddHostedService<BookTranslationWorker>();

        // ---------- Currencies (C-1) ----------
        services.AddOptions<CurrencyOptions>()
            .Bind(configuration.GetSection(CurrencyOptions.SectionName))
            .Validate(o => o.RefreshMinutes is >= 5 and <= 1440, "Currency:RefreshMinutes must be between 5 and 1440.")
            .Validate(o => o.MaxChangePercent is > 0 and <= 50, "Currency:MaxChangePercent must be between 0 and 50.")
            .Validate(o => o.StaleAfterDays is >= 1 and <= 30, "Currency:StaleAfterDays must be between 1 and 30.")
            .Validate(o => Uri.TryCreate(o.TcmbUrl, UriKind.Absolute, out _), "Currency:TcmbUrl must be an absolute URL.")
            .Validate(o => o.DefaultByLanguage.Values.All(c => CurrencyCodes.TryNormalize(c, out _)),
                "Currency:DefaultByLanguage may only use USD or TRY.")
            .ValidateOnStart();

        services.AddScoped<IExchangeRateRepository, ExchangeRateRepository>();
        services.AddHttpClient<IExchangeRateSource, TcmbRateSource>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("KitapEfendi/1.0");
        });
        services.AddHostedService<ExchangeRateRefresher>();

        var assistantProvider = configuration.GetSection(AssistantOptions.SectionName)
            .GetValue<AiProviderKind?>(nameof(AssistantOptions.Provider)) ?? AiProviderKind.Claude;

        if (assistantProvider == AiProviderKind.Claude)
        {
            services.AddHttpClient<ClaudeChatProvider>((sp, client) =>
            {
                var claude = sp.GetRequiredService<IOptions<AssistantOptions>>().Value.Claude;
                client.BaseAddress = new Uri(claude.BaseUrl);
                client.Timeout = TimeSpan.FromSeconds(claude.TimeoutSeconds);
                client.DefaultRequestHeaders.Add("x-api-key", claude.ApiKey);
                client.DefaultRequestHeaders.Add("anthropic-version", claude.ApiVersion);
            });
            services.AddScoped<IAiChatProvider>(sp => sp.GetRequiredService<ClaudeChatProvider>());
        }
        else
        {
            services.AddSingleton<IAiChatProvider, DisabledChatProvider>();
        }

        return services;
    }
}