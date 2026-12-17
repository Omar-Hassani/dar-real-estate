import type { components } from './generated/api-types';

/**
 * Friendly names over the types generated from the backend Swagger (npm run api:types).
 * Responses: every property is present (backend always serializes them) => DeepRequired.
 * Requests: kept as generated (optional fields stay optional).
 */
type S = components['schemas'];

/** Removes "?" recursively; keeps "| null" for genuinely nullable values. */
export type DeepRequired<T> = T extends (infer U)[]
  ? DeepRequired<U>[]
  : T extends object
    ? { [K in keyof T]-?: DeepRequired<T[K]> }
    : T;

// ---------- Envelope ----------
export interface ApiError { field: string; message: string; code?: string | null }
export interface ApiResponse<T> { success: boolean; data?: T; message?: string | null; errors?: ApiError[] | null; traceId?: string | null }
export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasPrevious: boolean;
  hasNext: boolean;
}

// ---------- Enums (string unions, as serialized by the API) ----------
export type OfferType = S['Enums.OfferType'];
export type RentPeriod = S['Enums.RentPeriod'];
export type ListingStatus = S['Enums.ListingStatus'];
export type FinishingType = S['Enums.FinishingType'];
export type FurnishingStatus = S['Enums.FurnishingStatus'];
export type PriceIndicator = S['Enums.PriceIndicator'];
export type AccountType = S['Enums.AccountType'];
export type VerificationStatus = S['Enums.VerificationStatus'];
export type OtpPurpose = S['Enums.OtpPurpose'];
export type OtpChannel = S['Enums.OtpChannel'];
export type Language = S['Enums.Language'];
export type MediaType = S['Enums.MediaType'];
export type AmenityCategory = S['Enums.AmenityCategory'];
export type NotificationFrequency = S['Enums.NotificationFrequency'];
/** [Flags] enums are arrays: ["Solar","Amperes"]. */
export type PowerBackupFlag = S['Enums.PowerBackup'][number];
export type WaterSourceFlag = S['Enums.WaterSource'][number];
export type DirectionFlag = S['Enums.Direction'][number];
export type ListingSort = S['Search.ListingSort'];

export const OFFER_TYPES: OfferType[] = ['Sale', 'Rent'];
export const RENT_PERIODS: RentPeriod[] = ['Daily', 'Monthly', 'Yearly'];
export const FINISHING_TYPES: FinishingType[] = ['Shell', 'Regular', 'Good', 'Deluxe', 'SuperDeluxe'];
export const FURNISHING_STATUSES: FurnishingStatus[] = ['Unfurnished', 'SemiFurnished', 'Furnished'];
export const POWER_BACKUPS: PowerBackupFlag[] = ['Solar', 'Amperes', 'Generator', 'Ups'];
export const WATER_SOURCES: WaterSourceFlag[] = ['Mains', 'Tank', 'Well'];
export const DIRECTIONS: DirectionFlag[] = ['North', 'South', 'East', 'West'];
export const LISTING_SORTS: ListingSort[] = ['Newest', 'PriceAsc', 'PriceDesc', 'Nearest', 'AreaDesc'];

// ---------- Auth ----------
export type AuthResponse = DeepRequired<S['Auth.AuthResponse']>;
export type CurrentUserDto = DeepRequired<S['Auth.CurrentUserDto']>;
export type OtpSentResponse = DeepRequired<S['Auth.OtpSentResponse']>;
export type OtpVerifiedResponse = DeepRequired<S['Auth.OtpVerifiedResponse']>;
export type SendOtpRequest = S['Auth.SendOtpRequest'];
export type VerifyOtpRequest = S['Auth.VerifyOtpRequest'];
export type RegisterRequest = S['Auth.RegisterRequest'];
export type PasswordLoginRequest = S['Auth.PasswordLoginRequest'];
export type ForgotPasswordRequest = S['Auth.ForgotPasswordRequest'];
export type ResetPasswordRequest = S['Auth.ResetPasswordRequest'];
export type ChangePasswordRequest = S['Auth.ChangePasswordRequest'];

// ---------- Users / agencies ----------
export type MyProfileDto = DeepRequired<S['Users.MyProfileDto']>;
export type PublicProfileDto = DeepRequired<S['Users.PublicProfileDto']>;
export type UpdateProfileRequest = S['Users.UpdateProfileRequest'];
export type AgencyDto = DeepRequired<S['Agencies.AgencyDto']>;
export type AgencyPublicDto = DeepRequired<S['Agencies.AgencyPublicDto']>;
export type AgencyUpsertRequest = S['Agencies.AgencyUpsertRequest'];
export type AgencyCardDto = DeepRequired<S['Agencies.AgencyCardDto']>;
export type VerificationDocumentDto = DeepRequired<S['Agencies.VerificationDocumentDto']>;
export type VerificationDocumentType = S['Enums.VerificationDocumentType'];
export const VERIFICATION_DOCUMENT_TYPES: VerificationDocumentType[] = ['AgencyLicense', 'CommercialRegister', 'NationalId', 'Passport', 'Other'];
export interface UploadedFileDto { url: string }

// ---------- Reference data ----------
export type GovernorateDto = DeepRequired<S['Locations.GovernorateDto']>;
export type CityDto = DeepRequired<S['Locations.CityDto']>;
export type NeighborhoodDto = DeepRequired<S['Locations.NeighborhoodDto']>;
export type LocationSuggestionDto = DeepRequired<S['Locations.LocationSuggestionDto']>;
export type ResolvedLocationDto = DeepRequired<S['Locations.ResolvedLocationDto']>;
export type LookupsBundleDto = DeepRequired<S['Lookups.LookupsBundleDto']>;
export type PropertyTypeDto = DeepRequired<S['Lookups.PropertyTypeDto']>;
export type AmenityGroupDto = DeepRequired<S['Lookups.AmenityGroupDto']>;
export type AmenityItemDto = DeepRequired<S['Lookups.AmenityItemDto']>;
export type SimpleLookupDto = DeepRequired<S['Lookups.SimpleLookupDto']>;
export type CurrencyDto = DeepRequired<S['Lookups.CurrencyDto']>;
export type ReportReasonDto = DeepRequired<S['Lookups.ReportReasonDto']>;
export type CurrentRatesDto = DeepRequired<S['ExchangeRates.CurrentRatesDto']>;
export type RateDto = DeepRequired<S['ExchangeRates.RateDto']>;
export type RatePointDto = DeepRequired<S['ExchangeRates.RatePointDto']>;

// ---------- Listings ----------
export type GeoPointDto = DeepRequired<S['Listings.GeoPointDto']>;
export type PriceDto = DeepRequired<S['Listings.PriceDto']>;
export type ListingCardDto = DeepRequired<S['Listings.ListingCardDto']>;
export type ListingDetailsDto = DeepRequired<S['Listings.ListingDetailsDto']>;
export type ListingEditDto = DeepRequired<S['Listings.ListingEditDto']>;
export type MyListingDto = DeepRequired<S['Listings.MyListingDto']>;
export type MyListingsSummaryDto = DeepRequired<S['Listings.MyListingsSummaryDto']>;
export type ListingStatusDto = DeepRequired<S['Listings.ListingStatusDto']>;
export type ContactInfoDto = DeepRequired<S['Listings.ContactInfoDto']>;
export type ListingUpsertRequest = S['Listings.ListingUpsertRequest'];
export type MediaDto = DeepRequired<S['Media.MediaDto']>;
export type UploadMediaResult = DeepRequired<S['Media.UploadMediaResult']>;

// ---------- Admin ----------
export type FraudRiskLevel = S['Enums.FraudRiskLevel'];
export type ReportStatus = S['Enums.ReportStatus'];
export type ReportAction = S['Enums.ReportAction'];
export type ModerationDecision = S['Enums.ModerationDecision'];
export type ExchangeRateType = S['Enums.ExchangeRateType'];
export type ExchangeRateSource = S['Enums.ExchangeRateSource'];
export type AuditAction = S['Enums.AuditAction'];
export const REPORT_STATUSES: ReportStatus[] = ['Open', 'UnderReview', 'Resolved', 'Dismissed'];
export const REPORT_ACTIONS: ReportAction[] = ['None', 'Warning', 'ListingEdited', 'ListingRemoved', 'UserSuspended', 'UserBanned'];
export const FRAUD_RISK_LEVELS: FraudRiskLevel[] = ['Low', 'Medium', 'High', 'Critical'];
export const AUDIT_ACTIONS: AuditAction[] = ['Created', 'Updated', 'SoftDeleted', 'Deleted'];
export type ModerationItemDto = DeepRequired<S['Admin.ModerationItemDto']>;
export type AdminListingDto = DeepRequired<S['Admin.AdminListingDto']>;
export type ModerationLogDto = DeepRequired<S['Admin.ModerationLogDto']>;
export type ApproveListingRequest = S['Admin.ApproveListingRequest'];
export type RejectListingRequest = S['Admin.RejectListingRequest'];
export type UnpublishListingRequest = S['Admin.UnpublishListingRequest'];
export type AdminReportDto = DeepRequired<S['Admin.AdminReportDto']>;
export type HandleReportRequest = S['Admin.HandleReportRequest'];
export type AdminUserDto = DeepRequired<S['Admin.AdminUserDto']>;
export type AdminUserDetailsDto = DeepRequired<S['Admin.AdminUserDetailsDto']>;
export type BanUserRequest = S['Admin.BanUserRequest'];
export type SetRolesRequest = S['Admin.SetRolesRequest'];
export type AdminAgencyDto = DeepRequired<S['Admin.AdminAgencyDto']>;
export type AdminAgencyDetailsDto = DeepRequired<S['Admin.AdminAgencyDetailsDto']>;
export type AdminDocumentDto = DeepRequired<S['Admin.AdminDocumentDto']>;
export type AdminRateDto = DeepRequired<S['Admin.AdminRateDto']>;
export type SetManualRateRequest = S['Admin.SetManualRateRequest'];
export type AdminStatsDto = DeepRequired<S['Admin.AdminStatsDto']>;
export type DailyCountDto = DeepRequired<S['Admin.DailyCountDto']>;
export type CountByNameDto = DeepRequired<S['Admin.CountByNameDto']>;
export type AuditLogDto = DeepRequired<S['Admin.AuditLogDto']>;

// ---------- Search & interaction ----------
export type SearchListingsQuery = S['Search.SearchListingsQuery'];
export type MapPointDto = DeepRequired<S['Search.MapPointDto']>;
export type MapPointsResult = DeepRequired<S['Search.MapPointsResult']>;
export type SearchCountDto = DeepRequired<S['Search.SearchCountDto']>;
export type FavoriteDto = DeepRequired<S['Favorites.FavoriteDto']>;
export type SavedSearchDto = DeepRequired<S['SavedSearches.SavedSearchDto']>;
export type CreateSavedSearchRequest = S['SavedSearches.CreateSavedSearchRequest'];
export type UpdateSavedSearchRequest = S['SavedSearches.UpdateSavedSearchRequest'];
export type CreateReportRequest = S['Reports.CreateReportRequest'];

// ---------- Chat ----------
// Optional objects (attachment, shared listing, last message) are omitted by the API when null, so they are
// re-typed as "| null" instead of DeepRequired's "always present".
export type MessageType = S['Enums.MessageType'];
export type MessageDeliveryState = S['Chat.MessageDeliveryState'];
export type ConversationFilter = S['Chat.ConversationFilter'];
export type ChatUserDto = DeepRequired<S['Chat.ChatUserDto']>;
export type ChatListingDto = DeepRequired<S['Chat.ChatListingDto']>;
export type ChatAttachmentDto = DeepRequired<S['Chat.ChatAttachmentDto']>;
export type LastMessageDto = DeepRequired<S['Chat.LastMessageDto']>;
export type MessageDto = Omit<DeepRequired<S['Chat.MessageDto']>, 'attachment' | 'sharedListing'> & {
  attachment: ChatAttachmentDto | null;
  sharedListing: ChatListingDto | null;
};
export type ConversationListItemDto = Omit<DeepRequired<S['Chat.ConversationListItemDto']>, 'lastMessage'> & {
  lastMessage: LastMessageDto | null;
};
export type ConversationDto = DeepRequired<S['Chat.ConversationDto']>;
export interface CursorPage<T> { items: T[]; nextCursor: string | null }
export interface MessagesPage { items: MessageDto[]; hasMoreBefore: boolean; hasMoreAfter: boolean }
export type ChatAlertDto = DeepRequired<S['Chat.ChatAlertDto']>;
export type ChatUnreadDto = Omit<DeepRequired<S['Chat.ChatUnreadDto']>, 'alert'> & { alert: ChatAlertDto | null };
export type BlockedUserDto = DeepRequired<S['Chat.BlockedUserDto']>;
export type SendMessageRequest = S['Chat.SendMessageRequest'];
export type StartConversationRequest = S['Chat.StartConversationRequest'];

// Hub-only payloads (not part of the REST schema).
export interface PresenceDto { userId: string; isOnline: boolean; lastSeenAt: string | null; hidden: boolean }
export interface TypingDto { conversationId: string; userId: string; isTyping: boolean }
export interface MessagesDeliveredDto { conversationId: string; messageIds: string[]; deliveredAt: string }
export interface MessagesReadDto { conversationId: string; readerId: string; upTo: string; readAt: string }

// ---------- Notifications ----------
export type NotificationType = S['Enums.NotificationType'];
export type NotificationChannel = S['Enums.NotificationChannel'];
/** data (deep-link payload) and body are omitted when null. */
export type NotificationDto = Omit<DeepRequired<S['Notifications.NotificationDto']>, 'data' | 'body' | 'linkPath'> & {
  body: string | null;
  linkPath: string | null;
  data: Record<string, unknown> | null;
};
export type NotificationUnreadDto = DeepRequired<S['Notifications.NotificationUnreadDto']>;
export type ChannelSettingDto = DeepRequired<S['Notifications.ChannelSettingDto']>;
export type NotificationTypeSettingDto = DeepRequired<S['Notifications.NotificationTypeSettingDto']>;
export type NotificationSettingsDto = Omit<DeepRequired<S['Notifications.NotificationSettingsDto']>, 'quietHoursStart' | 'quietHoursEnd'> & {
  quietHoursStart: string | null;
  quietHoursEnd: string | null;
};
export type UpdateNotificationSettingsRequest = S['Notifications.UpdateNotificationSettingsRequest'];
export type PreferenceUpdate = S['Notifications.PreferenceUpdate'];
