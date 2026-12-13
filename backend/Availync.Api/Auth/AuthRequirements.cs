using Microsoft.AspNetCore.Authorization;

namespace Availync.Api.Auth;

public sealed class VerifiedActiveUserRequirement : IAuthorizationRequirement { }

public sealed class LiveAdminRequirement : IAuthorizationRequirement { }

public sealed class ActiveProviderRequirement : IAuthorizationRequirement { }

public sealed class ProviderOnboardingRequirement : IAuthorizationRequirement { }
