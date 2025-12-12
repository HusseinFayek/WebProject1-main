using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HotelSystem.Data;
using System.ComponentModel.DataAnnotations;

namespace HotelSystem.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly SignInManager<IdentityUser> _signInManager;
        private readonly ApplicationDbContext _context;

        public AuthController(UserManager<IdentityUser> userManager, SignInManager<IdentityUser> signInManager, ApplicationDbContext context)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _context = context;
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterModel model)
        {
            if (model == null)
            {
                return BadRequest(new { success = false, message = "Invalid request data" });
            }

            if (string.IsNullOrWhiteSpace(model.Email))
            {
                return BadRequest(new { success = false, message = "Email is required" });
            }

            if (string.IsNullOrWhiteSpace(model.Password))
            {
                return BadRequest(new { success = false, message = "Password is required" });
            }

            if (model.Password != model.ConfirmPassword)
            {
                return BadRequest(new { success = false, message = "Passwords do not match" });
            }

            if (model.Password.Length < 6)
            {
                return BadRequest(new { success = false, message = "Password must be at least 6 characters long" });
            }

            // Check if user already exists
            var email = model.Email.Trim();
            
            // Only check by email - FindByEmailAsync handles normalization
            var existingUser = await _userManager.FindByEmailAsync(email);
            
            if (existingUser != null)
            {
                return BadRequest(new { 
                    success = false, 
                    message = "A user with this email already exists. Please try logging in instead.",
                    debugInfo = new { 
                        existingEmail = existingUser.Email,
                        existingNormalizedEmail = existingUser.NormalizedEmail,
                        existingUserName = existingUser.UserName,
                        searchedEmail = email
                    }
                });
            }

            // Create user - Identity will handle normalization automatically
            var user = new IdentityUser { UserName = email, Email = email };
            
            try
            {
                var result = await _userManager.CreateAsync(user, model.Password);

                if (result.Succeeded)
                {
                    // Verify the user was actually saved to database
                    var savedUser = await _userManager.FindByEmailAsync(email);
                    if (savedUser == null)
                    {
                        return BadRequest(new { 
                            success = false, 
                            message = "User creation succeeded but user was not found in database.",
                            suggestion = "Please check that database migrations have been applied. Run: dotnet ef database update"
                        });
                    }

                    await _signInManager.SignInAsync(user, isPersistent: false);
                    return Ok(new { 
                        success = true, 
                        message = "Registration successful", 
                        userId = user.Id,
                        email = user.Email,
                        verified = savedUser != null
                    });
                }
                else
                {
                    // If creation failed, return detailed errors
                    var errors = result.Errors.Select(e => e.Description).ToList();
                    var errorDetails = result.Errors.Select(e => new { 
                        code = e.Code, 
                        description = e.Description 
                    }).ToList();

                    return BadRequest(new { 
                        success = false, 
                        message = string.Join(", ", errors), 
                        errors = errors,
                        errorDetails = errorDetails
                    });
                }
            }
            catch (Exception ex)
            {
                return BadRequest(new { 
                    success = false, 
                    message = "Database error during user creation: " + ex.Message,
                    innerException = ex.InnerException?.Message,
                    suggestion = "Please check database connection and ensure migrations are applied"
                });
            }
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginModel model)
        {
            if (model == null)
            {
                return BadRequest(new { success = false, message = "Invalid request data" });
            }

            if (string.IsNullOrWhiteSpace(model.Email))
            {
                return BadRequest(new { success = false, message = "Email is required" });
            }

            if (string.IsNullOrWhiteSpace(model.Password))
            {
                return BadRequest(new { success = false, message = "Password is required" });
            }

            // FindByEmailAsync does normalization internally
            var email = model.Email.Trim();
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                return BadRequest(new { success = false, message = "Invalid email or password" });
            }

            // Use UserName for sign-in (Identity requirement)
            var userName = user.UserName ?? user.Email ?? email;
            var result = await _signInManager.PasswordSignInAsync(userName, model.Password, model.RememberMe, lockoutOnFailure: false);

            if (result.Succeeded)
            {
                bool isAdmin = false;
                try
                {
                    isAdmin = await _userManager.IsInRoleAsync(user, "Admin");
                }
                catch
                {
                    // Role system might not be set up yet
                }
                
                return Ok(new { 
                    success = true, 
                    message = "Login successful", 
                    userId = user.Id,
                    email = user.Email ?? string.Empty,
                    isAdmin = isAdmin
                });
            }

            if (result.IsLockedOut)
            {
                return BadRequest(new { success = false, message = "Account is locked out" });
            }

            if (result.IsNotAllowed)
            {
                return BadRequest(new { success = false, message = "Login not allowed. Please confirm your email." });
            }

            return BadRequest(new { success = false, message = "Invalid email or password" });
        }

        [HttpPost("forgot-password")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordModel model)
        {
            if (model == null || string.IsNullOrWhiteSpace(model.Email))
            {
                return BadRequest(new { success = false, message = "Email is required" });
            }

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user == null)
            {
                // Don't reveal that the user does not exist
                return Ok(new { success = true, message = "If the email exists, a password reset link has been sent." });
            }

            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var resetLink = Url.Action("ResetPassword", "Auth", new { token, email = user.Email }, Request.Scheme);

            // In a real application, send email here
            // For now, return the token (remove this in production)
            return Ok(new { 
                success = true, 
                message = "Password reset token generated",
                resetToken = token,
                resetLink = resetLink
            });
        }

        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordModel model)
        {
            if (model == null)
            {
                return BadRequest(new { success = false, message = "Invalid request data" });
            }

            if (string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrWhiteSpace(model.Token) || string.IsNullOrWhiteSpace(model.Password))
            {
                return BadRequest(new { success = false, message = "All fields are required" });
            }

            if (model.Password != model.ConfirmPassword)
            {
                return BadRequest(new { success = false, message = "Passwords do not match" });
            }

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user == null)
            {
                return BadRequest(new { success = false, message = "User not found" });
            }

            var result = await _userManager.ResetPasswordAsync(user, model.Token, model.Password);
            if (result.Succeeded)
            {
                return Ok(new { success = true, message = "Password reset successful" });
            }

            return BadRequest(new { success = false, errors = result.Errors.Select(e => e.Description) });
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            return Ok(new { success = true, message = "Logged out successfully" });
        }

        [HttpGet("check-auth")]
        public async Task<IActionResult> CheckAuth()
        {
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                var user = await _userManager.GetUserAsync(User);
                if (user == null)
                {
                    return Ok(new { authenticated = false });
                }

                bool isAdmin = false;
                try
                {
                    isAdmin = await _userManager.IsInRoleAsync(user, "Admin");
                }
                catch
                {
                    // Role system might not be set up yet
                }
                return Ok(new { 
                    authenticated = true, 
                    email = user.Email ?? string.Empty,
                    userId = user.Id,
                    isAdmin = isAdmin
                });
            }
            return Ok(new { authenticated = false });
        }

        [HttpGet("verify-db")]
        public async Task<IActionResult> VerifyDatabase()
        {
            try
            {
                // Check if we can query users via UserManager
                var userCount = _userManager.Users.Count();
                var allUsers = _userManager.Users.Select(u => new { 
                    Id = u.Id, 
                    Email = u.Email ?? "null", 
                    NormalizedEmail = u.NormalizedEmail ?? "null",
                    UserName = u.UserName ?? "null",
                    NormalizedUserName = u.NormalizedUserName ?? "null",
                    EmailConfirmed = u.EmailConfirmed
                }).ToList();

                // Also check directly from database
                var dbUsers = await _context.Users.Select(u => new {
                    Id = u.Id,
                    Email = u.Email ?? "null",
                    NormalizedEmail = u.NormalizedEmail ?? "null",
                    UserName = u.UserName ?? "null",
                    NormalizedUserName = u.NormalizedUserName ?? "null"
                }).ToListAsync();

                return Ok(new { 
                    success = true, 
                    message = "Database connection successful",
                    userCount = userCount,
                    allUsers = allUsers,
                    dbUsers = dbUsers,
                    tablesExist = true,
                    note = "AspNetUsers table should have: Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, EmailConfirmed"
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { 
                    success = false, 
                    message = "Database error: " + ex.Message,
                    details = ex.ToString()
                });
            }
        }

        [HttpDelete("clear-test-users")]
        public async Task<IActionResult> ClearTestUsers()
        {
            try
            {
                // WARNING: This deletes all users - use with caution!
                var users = _userManager.Users.ToList();
                var deletedCount = 0;
                
                foreach (var user in users)
                {
                    var result = await _userManager.DeleteAsync(user);
                    if (result.Succeeded)
                    {
                        deletedCount++;
                    }
                }

                return Ok(new { 
                    success = true, 
                    message = $"Deleted {deletedCount} user(s)",
                    totalUsers = users.Count,
                    deletedCount = deletedCount
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { 
                    success = false, 
                    message = "Error clearing users: " + ex.Message
                });
            }
        }
    }

    public class RegisterModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        [StringLength(100, ErrorMessage = "The {0} must be at least {2} characters long.", MinimumLength = 6)]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class LoginModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        public bool RememberMe { get; set; }
    }

    public class ForgotPasswordModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;
    }

    public class ResetPasswordModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        public string Token { get; set; } = string.Empty;

        [Required]
        [StringLength(100, ErrorMessage = "The {0} must be at least {2} characters long.", MinimumLength = 6)]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
