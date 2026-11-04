using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace Karmobil.Api.Auth;

/// <summary>
/// Oturum jetonu üretimi. Yetkiler jetona GÖMÜLMEZ; her istekte
/// OturumServisi veritabanından okur (yetki değişikliği anında etkili olsun).
/// </summary>
public sealed class AuthService(AuthKey authKey)
{
    /// <summary>Yöneticinin "kullanıcı olarak giriş" jetonunda yöneticinin kullanıcı adı.</summary>
    public const string VekilYoneticiClaim = "vekil_yonetici";

    // Kullanıcı olarak giriş jetonu kısa ömürlü: yönetici işini bitirip panele döner.
    private static readonly TimeSpan VekilSuresi = TimeSpan.FromHours(4);

    public string JetonUret(int kullaniciId, string kullaniciAdi, string? vekilYonetici = null)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, kullaniciId.ToString()),
            new("kullanici_adi", kullaniciAdi),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        if (vekilYonetici is not null) claims.Add(new Claim(VekilYoneticiClaim, vekilYonetici));

        var kimlikBilgisi = new SigningCredentials(authKey.SigningKey, SecurityAlgorithms.HmacSha256);

        var jwt = new JwtSecurityToken(
            claims: claims,
            expires: DateTime.UtcNow.Add(vekilYonetici is null ? authKey.GecerlilikSuresi : VekilSuresi),
            signingCredentials: kimlikBilgisi);

        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }
}
