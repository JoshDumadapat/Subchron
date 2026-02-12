using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using BCrypt.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Subchron.API.Data;
using Subchron.API.Models.Auth;
using Subchron.API.Models.Entities;
using Subchron.API.Services;

namespace Subchron.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly SubchronDbContext _db;
    private readonly RecaptchaService _recaptcha;
    private readonly EmailService _email;
    private readonly JwtTokenService _jwt;

    // Track failed login attempts per IP - key: IP address, value: (attempt count, last attempt time)
    private static readonly ConcurrentDictionary<string, (int Count, DateTime LastAttempt)> _loginAttempts = new();

    // Track forgot password attempts per IP - key: IP address, value: (attempt count, last attempt time)
    private static readonly ConcurrentDictionary<string, (int Count, DateTime LastAttempt)> _forgotPasswordAttempts = new();

    private const int MaxAttemptsBeforeCaptcha = 3;
    private static readonly TimeSpan LoginAttemptWindow = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ForgotPasswordAttemptWindow = TimeSpan.FromMinutes(5);

    public AuthController(SubchronDbContext db, RecaptchaService recaptcha, EmailService email, JwtTokenService jwt)
    {
        _db = db;
        _recaptcha = recaptcha;
        _email = email;
        _jwt = jwt;
    }

    /// <summary>
    /// Check if reCAPTCHA is required for login for the current IP.
    /// </summary>
    [HttpGet("captcha-required")]
    public IActionResult IsCaptchaRequired()
    {
        var ip = GetClientIp();
        var required = IsLoginCaptchaRequired(ip);
        return Ok(new { required });
    }

    /// <summary>
    /// Check if reCAPTCHA is required for forgot password for the current IP.
    /// </summary>
    [HttpGet("forgot-password-captcha-required")]
    public IActionResult IsForgotPasswordCaptchaRequired()
    {
        var ip = GetClientIp();
        var required = IsForgotPasswordCaptchaRequiredForIp(ip);
        return Ok(new { required });
    }

    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest req)
    {
        var ip = GetClientIp();
        var captchaRequired = IsLoginCaptchaRequired(ip);

        // 1) If captcha is required, validate it first
        if (captchaRequired)
        {
            if (string.IsNullOrWhiteSpace(req.RecaptchaToken))
            {
                return BadRequest(new LoginResponse
                {
                    Ok = false,
                    Message = "Please complete the CAPTCHA verification.",
                    RequiresCaptcha = true
                });
            }

            if (!await _recaptcha.VerifyAsync(req.RecaptchaToken))
            {
                return BadRequest(new LoginResponse
                {
                    Ok = false,
                    Message = "CAPTCHA verification failed. Please try again.",
                    RequiresCaptcha = true
                });
            }
        }

        // 2) Normalize email once
        var email = req.Email?.Trim().ToLowerInvariant() ?? "";
        if (string.IsNullOrEmpty(email))
        {
            return BadRequest(new LoginResponse
            {
                Ok = false,
                Message = "Email is required.",
                RequiresCaptcha = captchaRequired
            });
        }

        // 3) Single optimized DB query - project only needed fields
        var user = await _db.Users
            .AsNoTracking()
            .Where(u => u.Email.ToLower() == email)
            .Select(u => new
            {
                u.UserID,
                u.OrgID,
                u.Password,
                u.IsActive,
                u.TotpEnabled,
                Role = u.UserRoles.Select(ur => ur.Role.RoleName).FirstOrDefault()
            })
            .FirstOrDefaultAsync();

        // 4) Fast-fail: user not found or inactive
        if (user is null || !user.IsActive)
        {
            RecordLoginAttempt(ip);
            var nowRequiresCaptcha = IsLoginCaptchaRequired(ip);

            return Unauthorized(new LoginResponse
            {
                Ok = false,
                Message = "Invalid email or password.",
                RequiresCaptcha = nowRequiresCaptcha
            });
        }

        // 5) Verify password
        if (!BCrypt.Net.BCrypt.Verify(req.Password, user.Password))
        {
            RecordLoginAttempt(ip);
            var nowRequiresCaptcha = IsLoginCaptchaRequired(ip);

            return Unauthorized(new LoginResponse
            {
                Ok = false,
                Message = "Invalid email or password.",
                RequiresCaptcha = nowRequiresCaptcha
            });
        }

        // 6) Success - clear failed attempts for this IP
        ClearLoginAttempts(ip);

        // 7) TOTP required?
        if (user.TotpEnabled)
        {
            return Ok(new LoginResponse
            {
                Ok = true,
                RequiresTotp = true,
                Message = "TOTP required."
            });
        }

        // 8) Success - update LastLoginAt
        var role = user.Role ?? "Employee";
        _ = UpdateLastLoginAsync(user.UserID);

        return Ok(new LoginResponse
        {
            Ok = true,
            UserId = user.UserID,
            OrgId = user.OrgID,
            Role = role
        });
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest req)
    {
        var ip = GetClientIp();
        var captchaRequired = IsForgotPasswordCaptchaRequiredForIp(ip);

        // 1) If captcha is required, validate it first
        if (captchaRequired)
        {
            if (string.IsNullOrWhiteSpace(req.RecaptchaToken))
            {
                return BadRequest(new
                {
                    ok = false,
                    message = "Please complete the CAPTCHA verification.",
                    requiresCaptcha = true
                });
            }

            if (!await _recaptcha.VerifyAsync(req.RecaptchaToken))
            {
                return BadRequest(new
                {
                    ok = false,
                    message = "CAPTCHA verification failed. Please try again.",
                    requiresCaptcha = true
                });
            }
        }

        var email = req.Email?.Trim().ToLowerInvariant() ?? "";
        if (string.IsNullOrEmpty(email))
        {
            return BadRequest(new
            {
                ok = false,
                message = "Email is required.",
                requiresCaptcha = captchaRequired
            });
        }

        // Record this attempt (before checking if user exists - to prevent enumeration timing attacks)
        RecordForgotPasswordAttempt(ip);
        var nowRequiresCaptcha = IsForgotPasswordCaptchaRequiredForIp(ip);

        var user = await _db.Users.FirstOrDefaultAsync(x => x.Email.ToLower() == email);

        // Always return success to prevent account enumeration
        if (user is null)
        {
            return Ok(new { ok = true, requiresCaptcha = nowRequiresCaptcha });
        }

        // Generate token
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var tokenHash = Sha256Base64(token);
        var expires = DateTime.UtcNow.AddMinutes(30);

        _db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserID = user.UserID,
            TokenHash = tokenHash,
            ExpiresAt = expires
        });

        await _db.SaveChangesAsync();

        // Build reset URL and get web base URL for logo
        var webBaseUrl =
            Request.Headers["Origin"].FirstOrDefault()
            ?? Request.Headers["Referer"].FirstOrDefault()?.TrimEnd('/')
            ?? $"{Request.Scheme}://{Request.Host}";

        if (Uri.TryCreate(webBaseUrl, UriKind.Absolute, out var uri))
        {
            webBaseUrl = $"{uri.Scheme}://{uri.Host}" +
                         (uri.Port != 80 && uri.Port != 443 ? $":{uri.Port}" : "");
        }

        var resetUrl =
            $"{webBaseUrl}/Auth/ResetPassword?email={Uri.EscapeDataString(user.Email)}&code={Uri.EscapeDataString(token)}";

        // Pass webBaseUrl so email template can construct logo URL
        var html = EmailTemplates.GetPasswordResetHtml(resetUrl, user.Email, logoUrl: null, webBaseUrl: webBaseUrl);
        await _email.SendAsync(user.Email, "Reset your Subchron password", html);

        return Ok(new { ok = true, requiresCaptcha = nowRequiresCaptcha });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest req)
    {
        // Reset password always requires captcha for security
        if (!await _recaptcha.VerifyAsync(req.RecaptchaToken))
        {
            return BadRequest(new { ok = false, message = "CAPTCHA verification failed." });
        }

        var email = req.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(x => x.Email.ToLower() == email);

        if (user is null)
        {
            return BadRequest(new { ok = false, message = "Invalid request." });
        }

        var tokenHash = Sha256Base64(req.Code);

        var prt = await _db.PasswordResetTokens
            .Where(x => x.UserID == user.UserID && x.TokenHash == tokenHash && x.UsedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync();

        if (prt is null || prt.ExpiresAt < DateTime.UtcNow)
        {
            return BadRequest(new { ok = false, message = "Reset code is invalid or expired." });
        }

        user.Password = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        prt.UsedAt = DateTime.UtcNow;

        // Clear forgot password attempts on successful reset
        var ip = GetClientIp();
        ClearForgotPasswordAttempts(ip);

        await _db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    [HttpPost("external-login")]
    public async Task<ActionResult<ExternalLoginResponse>> ExternalLogin([FromBody] ExternalLoginRequest req)
    {
        var provider = (req.Provider ?? "").Trim();
        var externalId = (req.ExternalId ?? "").Trim();
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var name = (req.Name ?? "").Trim();

        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(externalId))
            return BadRequest(new ExternalLoginResponse { Ok = false, Message = "Provider/external id required." });

        var user = await _db.Users
            .Include(u => u.UserRoles)
            .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.ExternalProvider == provider && u.ExternalId == externalId);

        if (user == null && !string.IsNullOrWhiteSpace(email))
        {
            user = await _db.Users
                .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                .FirstOrDefaultAsync(u => u.Email.ToLower() == email);

            if (user != null)
            {
                user.ExternalProvider = provider;
                user.ExternalId = externalId;
                user.EmailVerified = true;
                await _db.SaveChangesAsync();
            }
        }

        if (user == null)
        {
            return Ok(new ExternalLoginResponse
            {
                Ok = false,
                RequiresSignup = true,
                Email = email,
                Name = name
            });
        }

        var role = user.UserRoles.Select(ur => ur.Role.RoleName).FirstOrDefault() ?? "Employee";

        return Ok(new ExternalLoginResponse
        {
            Ok = true,
            UserId = user.UserID,
            OrgId = user.OrgID,
            Role = role
        });
    }


    [HttpPost("signup")]
    public async Task<ActionResult<SignupResponse>> Signup([FromBody] SignupRequest req)
    {
        var ip = GetClientIp();

        var isExternal = !string.IsNullOrWhiteSpace(req.ExternalProvider) && !string.IsNullOrWhiteSpace(req.ExternalId);

        // Only require captcha for email/password signup
        if (!isExternal)
        {
            if (!await _recaptcha.VerifyAsync(req.RecaptchaToken))
            {
                return BadRequest(new SignupResponse { Ok = false, Message = "CAPTCHA verification failed." });
            }
        }

        // 2. Normalize inputs
        var orgName = (req.OrgName ?? "").Trim();
        var orgCode = (req.OrgCode ?? "").Trim().ToUpperInvariant();
        var email = (req.AdminEmail ?? "").Trim().ToLowerInvariant();
        var adminName = (req.AdminName ?? "").Trim();
        var mode = (req.AttendanceMode ?? "QR").Trim();
        var billing = (req.BillingCycle ?? "Monthly").Trim();

        if (string.IsNullOrWhiteSpace(orgName) || string.IsNullOrWhiteSpace(orgCode))
            return BadRequest(new SignupResponse { Ok = false, Message = "Organization name/code required." });

        if (!isExternal && string.IsNullOrWhiteSpace(req.Password))
            return BadRequest(new SignupResponse { Ok = false, Message = "Admin email/password required." });

        // 3. Validate uniqueness
        if (await _db.Organizations.AnyAsync(o => o.OrgCode == orgCode))
            return Conflict(new SignupResponse { Ok = false, Message = "Organization code already exists." });

        if (await _db.Users.AnyAsync(u => u.Email.ToLower() == email))
            return Conflict(new SignupResponse { Ok = false, Message = "Email already registered." });

        var plan = await _db.Plans.FirstOrDefaultAsync(p => p.PlanID == req.PlanId && p.IsActive);

        if (plan is null)
            return BadRequest(new SignupResponse { Ok = false, Message = "Invalid plan." });

        // 4. Transaction — CRITICAL
        await using var tx = await _db.Database.BeginTransactionAsync();

        try
        {
            // CREATE ORGANIZATION
            var org = new Organization
            {
                OrgName = orgName,
                OrgCode = orgCode,
                Status = "Trial"
            };

            _db.Organizations.Add(org);
            await _db.SaveChangesAsync();

            // CREATE ORG SETTINGS (1:1 PK=FK)
            _db.OrganizationSettings.Add(new OrganizationSettings
            {
                OrgID = org.OrgID,
                Timezone = "Asia/Manila",
                Currency = "PHP",
                AttendanceMode = mode,
                RoundRule = "None"
            });

            // CREATE SUBSCRIPTION
            _db.Subscriptions.Add(new Subscription
            {
                OrgID = org.OrgID,
                PlanID = plan.PlanID,
                AttendanceMode = mode,
                BasePrice = plan.BasePrice,
                ModePrice = 0m,
                FinalPrice = plan.BasePrice,
                BillingCycle = billing,
                StartDate = DateTime.UtcNow.Date,
                Status = "Trial"
            });

            // CREATE ADMIN USER
            var user = new User
            {
                OrgID = org.OrgID,
                Name = string.IsNullOrWhiteSpace(adminName) ? email : adminName,
                Email = email,
                Password = BCrypt.Net.BCrypt.HashPassword(isExternal ? Guid.NewGuid().ToString("N") : req.Password),
                IsActive = true,
                TotpEnabled = false,
                ExternalProvider = isExternal ? req.ExternalProvider : null,
                ExternalId = isExternal ? req.ExternalId : null,
                EmailVerified = isExternal
            };

            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            // ASSIGN ROLE
            var orgAdminRole = await _db.Roles.FirstAsync(r => r.RoleName == "OrgAdmin");

            _db.UserRoles.Add(new UserRole
            {
                UserID = user.UserID,
                RoleID = orgAdminRole.RoleID
            });

            // OPTIONAL EMPLOYEE RECORD
            _db.Employees.Add(new Employee
            {
                OrgID = org.OrgID,
                UserID = user.UserID,
                EmpNumber = "ADMIN-001",
                LastName = adminName,
                FirstName = adminName,
                EmploymentStatus = "Active",
                EmploymentType = "Regular"
            });

            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new SignupResponse
            {
                Ok = true,
                OrgId = org.OrgID,
                UserId = user.UserID,
                Role = "OrgAdmin"
            });
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }


    #region Helper Methods

    private string GetClientIp()
    {
        var forwardedFor = HttpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrEmpty(forwardedFor))
        {
            return forwardedFor.Split(',')[0].Trim();
        }

        return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    // ===== LOGIN ATTEMPT TRACKING =====

    private bool IsLoginCaptchaRequired(string ip)
    {
        CleanupOldAttempts(_loginAttempts, LoginAttemptWindow);

        if (_loginAttempts.TryGetValue(ip, out var attempt))
        {
            if (DateTime.UtcNow - attempt.LastAttempt < LoginAttemptWindow)
            {
                return attempt.Count >= MaxAttemptsBeforeCaptcha;
            }
        }

        return false;
    }

    private void RecordLoginAttempt(string ip)
    {
        _loginAttempts.AddOrUpdate(
            ip,
            (1, DateTime.UtcNow),
            (key, existing) =>
            {
                if (DateTime.UtcNow - existing.LastAttempt >= LoginAttemptWindow)
                {
                    return (1, DateTime.UtcNow);
                }

                return (existing.Count + 1, DateTime.UtcNow);
            });
    }

    private void ClearLoginAttempts(string ip)
    {
        _loginAttempts.TryRemove(ip, out _);
    }

    // ===== FORGOT PASSWORD ATTEMPT TRACKING =====

    private bool IsForgotPasswordCaptchaRequiredForIp(string ip)
    {
        CleanupOldAttempts(_forgotPasswordAttempts, ForgotPasswordAttemptWindow);

        if (_forgotPasswordAttempts.TryGetValue(ip, out var attempt))
        {
            if (DateTime.UtcNow - attempt.LastAttempt < ForgotPasswordAttemptWindow)
            {
                return attempt.Count >= MaxAttemptsBeforeCaptcha;
            }
        }

        return false;
    }

    private void RecordForgotPasswordAttempt(string ip)
    {
        _forgotPasswordAttempts.AddOrUpdate(
            ip,
            (1, DateTime.UtcNow),
            (key, existing) =>
            {
                if (DateTime.UtcNow - existing.LastAttempt >= ForgotPasswordAttemptWindow)
                {
                    return (1, DateTime.UtcNow);
                }

                return (existing.Count + 1, DateTime.UtcNow);
            });
    }

    private void ClearForgotPasswordAttempts(string ip)
    {
        _forgotPasswordAttempts.TryRemove(ip, out _);
    }

    // ===== SHARED HELPERS =====

    private static void CleanupOldAttempts(
        ConcurrentDictionary<string, (int Count, DateTime LastAttempt)> dict,
        TimeSpan window)
    {
        var cutoff = DateTime.UtcNow - window;

        var keysToRemove = dict
            .Where(kvp => kvp.Value.LastAttempt < cutoff)
            .Select(kvp => kvp.Key)
            .ToList();

        foreach (var key in keysToRemove)
        {
            dict.TryRemove(key, out _);
        }
    }

    private async Task UpdateLastLoginAsync(int userId)
    {
        try
        {
            await _db.Users
                .Where(u => u.UserID == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastLoginAt, DateTime.UtcNow));
        }
        catch
        {
            // Silently ignore - non-critical
        }
    }

    private static string Sha256Base64(string raw)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToBase64String(bytes);
    }

    #endregion
}
