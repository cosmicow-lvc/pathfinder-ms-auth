namespace ms_auth.Services;

public sealed record JwtTokenOptions(string SigningKey, string Issuer, string Audience);
