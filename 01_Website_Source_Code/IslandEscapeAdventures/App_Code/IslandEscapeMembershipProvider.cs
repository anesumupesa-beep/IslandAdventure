using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Security.Cryptography;
using System.Web.Security;

public class IslandEscapeMembershipProvider : MembershipProvider
{
    private const int LockoutDurationMinutes = 15;

    // Constant-time dummy PBKDF2 hash used when an email does not exist to prevent timing enumeration (V11 / CWE-204)
    private const string DummyPbkdf2Hash = "PBKDF2$SHA256$100000$wCB3DKjeWYByp0Emdcurng==$6k8AFll24uOAHZZD0XTtyTdd9pxvXCbzn5iAK+Q6RLQ=";

    public override string ApplicationName { get; set; }
    public override bool EnablePasswordReset { get { return false; } }
    public override bool EnablePasswordRetrieval { get { return false; } }
    public override bool RequiresQuestionAndAnswer { get { return false; } }
    public override bool RequiresUniqueEmail { get { return true; } }
    public override int MaxInvalidPasswordAttempts { get { return 5; } }
    public override int PasswordAttemptWindow { get { return 10; } }
    public override MembershipPasswordFormat PasswordFormat { get { return MembershipPasswordFormat.Hashed; } }
    public override int MinRequiredPasswordLength { get { return Helpers.MinPasswordLength; } }
    public override int MinRequiredNonAlphanumericCharacters { get { return 1; } }
    public override string PasswordStrengthRegularExpression { get { return Helpers.PasswordPolicyRegex; } }

    public override bool ValidateUser(string username, string password)
    {
        string email = NormalizeEmail(username);
        if (string.IsNullOrEmpty(email))
        {
            Helpers.VerifyPassword(password ?? string.Empty, DummyPbkdf2Hash);
            return false;
        }

        string sql = @"SELECT UserID, PasswordHash, IsActive, FailedLoginCount, FailedLoginWindowStartUtc, LockoutEndUtc
                       FROM Users
                       WHERE Email = @Email";
        DataTable dt = DBHelper.ExecuteQuery(sql, new List<SqlParameter> { DBHelper.ParamString("@Email", email, 150) });

        if (dt.Rows.Count == 0)
        {
            // Run full PBKDF2 derivation anyway so response latency does not reveal whether an email exists (V11)
            Helpers.VerifyPassword(password ?? string.Empty, DummyPbkdf2Hash);
            AuditLogger.Log("LOGIN_FAILURE", "Failure", "Authentication failed for non-existent email.", null, email);
            return false;
        }

        DataRow row = dt.Rows[0];
        int userId = Convert.ToInt32(row["UserID"]);
        string storedHash = row["PasswordHash"].ToString();
        bool isActive = Convert.ToBoolean(row["IsActive"]);
        DateTime nowUtc = DateTime.UtcNow;

        // 1. Enforce account lockout window before accepting credentials (V03)
        if (row["LockoutEndUtc"] != DBNull.Value)
        {
            DateTime lockoutEndUtc = Convert.ToDateTime(row["LockoutEndUtc"]);
            if (lockoutEndUtc > nowUtc)
            {
                Helpers.VerifyPassword(password ?? string.Empty, storedHash);
                AuditLogger.Log("LOGIN_LOCKED_OUT", "Blocked", "Login rejected while account lockout is active.", userId, email);
                return false;
            }
        }

        // 2. Always verify password before checking IsActive so deactivated status cannot be enumerated (V11)
        bool passwordValid = Helpers.VerifyPassword(password ?? string.Empty, storedHash);

        if (!passwordValid)
        {
            RecordFailedLoginAttempt(row, userId, email, nowUtc);
            return false;
        }

        if (!isActive)
        {
            AuditLogger.Log("LOGIN_FAILURE", "Blocked", "Login rejected because account is deactivated.", userId, email);
            return false;
        }

        // 3. Successful login: clear any prior failed-attempt counters
        if (Convert.ToInt32(row["FailedLoginCount"]) > 0 || row["LockoutEndUtc"] != DBNull.Value)
        {
            DBHelper.ExecuteNonQuery(
                @"UPDATE Users
                  SET FailedLoginCount = 0,
                      FailedLoginWindowStartUtc = NULL,
                      LockoutEndUtc = NULL
                  WHERE UserID = @ID",
                new List<SqlParameter> { DBHelper.ParamInt("@ID", userId) });
        }

        return true;
    }

    private void RecordFailedLoginAttempt(DataRow row, int userId, string email, DateTime nowUtc)
    {
        int failedCount = row["FailedLoginCount"] != DBNull.Value ? Convert.ToInt32(row["FailedLoginCount"]) : 0;
        DateTime? windowStartUtc = row["FailedLoginWindowStartUtc"] != DBNull.Value
            ? (DateTime?)Convert.ToDateTime(row["FailedLoginWindowStartUtc"])
            : null;

        if (!windowStartUtc.HasValue || windowStartUtc.Value.AddMinutes(PasswordAttemptWindow) < nowUtc)
        {
            failedCount = 1;
            windowStartUtc = nowUtc;
        }
        else
        {
            failedCount = failedCount + 1;
        }

        if (failedCount >= MaxInvalidPasswordAttempts)
        {
            DateTime lockoutUntilUtc = nowUtc.AddMinutes(LockoutDurationMinutes);
            DBHelper.ExecuteNonQuery(
                @"UPDATE Users
                  SET FailedLoginCount = @Count,
                      FailedLoginWindowStartUtc = @WindowStart,
                      LockoutEndUtc = @LockoutEnd
                  WHERE UserID = @ID",
                new List<SqlParameter>
                {
                    DBHelper.ParamInt("@Count", failedCount),
                    DBHelper.Param("@WindowStart", windowStartUtc.Value),
                    DBHelper.Param("@LockoutEnd", lockoutUntilUtc),
                    DBHelper.ParamInt("@ID", userId)
                });

            AuditLogger.Log(
                "ACCOUNT_LOCKED",
                "Blocked",
                "Account locked for " + LockoutDurationMinutes + " minutes after " + failedCount + " failed login attempts.",
                userId,
                email);
        }
        else
        {
            DBHelper.ExecuteNonQuery(
                @"UPDATE Users
                  SET FailedLoginCount = @Count,
                      FailedLoginWindowStartUtc = @WindowStart
                  WHERE UserID = @ID",
                new List<SqlParameter>
                {
                    DBHelper.ParamInt("@Count", failedCount),
                    DBHelper.Param("@WindowStart", windowStartUtc.Value),
                    DBHelper.ParamInt("@ID", userId)
                });

            AuditLogger.Log(
                "LOGIN_FAILURE",
                "Failure",
                "Invalid password attempt (" + failedCount + " of " + MaxInvalidPasswordAttempts + ").",
                userId,
                email);
        }
    }

    public override MembershipUser CreateUser(
        string username,
        string password,
        string email,
        string passwordQuestion,
        string passwordAnswer,
        bool isApproved,
        object providerUserKey,
        out MembershipCreateStatus status)
    {
        string normalizedEmail = NormalizeEmail(!string.IsNullOrWhiteSpace(email) ? email : username);

        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            status = MembershipCreateStatus.InvalidEmail;
            return null;
        }

        string policyError;
        if (!Helpers.ValidatePasswordPolicy(password, out policyError))
        {
            status = MembershipCreateStatus.InvalidPassword;
            return null;
        }

        int exists = Convert.ToInt32(DBHelper.ExecuteScalar(
            "SELECT COUNT(*) FROM Users WHERE Email = @Email",
            new List<SqlParameter> { DBHelper.ParamString("@Email", normalizedEmail, 150) }));

        if (exists > 0)
        {
            status = MembershipCreateStatus.DuplicateEmail;
            return null;
        }

        string displayName = string.IsNullOrWhiteSpace(username) ? normalizedEmail : username.Trim();
        string sql = @"INSERT INTO Users (FullName, Email, PasswordHash, Role, IsActive)
                       OUTPUT INSERTED.UserID
                       VALUES (@FullName, @Email, @PasswordHash, 'Customer', @IsActive)";

        int userId = Convert.ToInt32(DBHelper.ExecuteScalar(sql, new List<SqlParameter>
        {
            DBHelper.ParamString("@FullName", displayName, 100),
            DBHelper.ParamString("@Email", normalizedEmail, 150),
            DBHelper.ParamString("@PasswordHash", Helpers.HashPassword(password), 256),
            DBHelper.ParamBit("@IsActive", isApproved)
        }));

        status = MembershipCreateStatus.Success;
        return BuildMembershipUser(userId, displayName, normalizedEmail, isApproved, false, DateTime.Now);
    }

    public MembershipCreateStatus CreateIslandEscapeUser(string fullName, string email, string password, string phone, string address)
    {
        string normalizedEmail = NormalizeEmail(email);

        if (string.IsNullOrWhiteSpace(normalizedEmail))
            return MembershipCreateStatus.InvalidEmail;

        string policyError;
        if (!Helpers.ValidatePasswordPolicy(password, out policyError))
            return MembershipCreateStatus.InvalidPassword;

        int exists = Convert.ToInt32(DBHelper.ExecuteScalar(
            "SELECT COUNT(*) FROM Users WHERE Email = @Email",
            new List<SqlParameter> { DBHelper.ParamString("@Email", normalizedEmail, 150) }));

        if (exists > 0)
            return MembershipCreateStatus.DuplicateEmail;

        string sql = @"INSERT INTO Users (FullName, Email, PasswordHash, Phone, Address, Role, IsActive, MustChangePassword)
                       VALUES (@FullName, @Email, @PasswordHash, @Phone, @Address, 'Customer', 1, 0)";

        DBHelper.ExecuteNonQuery(sql, new List<SqlParameter>
        {
            DBHelper.ParamString("@FullName", fullName, 100),
            DBHelper.ParamString("@Email", normalizedEmail, 150),
            DBHelper.ParamString("@PasswordHash", Helpers.HashPassword(password), 256),
            DBHelper.ParamString("@Phone", phone, 20),
            DBHelper.ParamString("@Address", address, 250)
        });

        return MembershipCreateStatus.Success;
    }

    public override bool ChangePassword(string username, string oldPassword, string newPassword)
    {
        string policyError;
        if (!Helpers.ValidatePasswordPolicy(newPassword, out policyError))
            return false;

        if (!ValidateUser(username, oldPassword))
            return false;

        return SetPassword(username, newPassword);
    }

    /// <summary>
    /// Verifies the user's current password, enforces strong password complexity,
    /// clears MustChangePassword, and invalidates previous session tokens (V02/V03/V06/V08).
    /// </summary>
    public bool ChangePasswordWithVerification(int userId, string currentPassword, string newPassword, out string errorMessage)
    {
        if (userId <= 0)
        {
            errorMessage = "Invalid user session.";
            return false;
        }

        if (string.IsNullOrEmpty(currentPassword))
        {
            errorMessage = "Current password is required to set a new password.";
            return false;
        }

        if (!Helpers.ValidatePasswordPolicy(newPassword, out errorMessage))
        {
            return false;
        }

        DataTable dt = DBHelper.ExecuteQuery(
            "SELECT Email, PasswordHash, IsActive FROM Users WHERE UserID = @ID",
            new List<SqlParameter> { DBHelper.ParamInt("@ID", userId) });

        if (dt.Rows.Count == 0 || !Convert.ToBoolean(dt.Rows[0]["IsActive"]))
        {
            errorMessage = "Account is unavailable.";
            return false;
        }

        string email = dt.Rows[0]["Email"].ToString();
        string storedHash = dt.Rows[0]["PasswordHash"].ToString();

        if (!Helpers.VerifyPassword(currentPassword, storedHash))
        {
            AuditLogger.Log("PASSWORD_CHANGE_FAILED", "Failure", "Current password verification failed during profile password change.", userId, email);
            errorMessage = "Current password is incorrect.";
            return false;
        }

        if (Helpers.VerifyPassword(newPassword, storedHash))
        {
            errorMessage = "New password must be different from your current password.";
            return false;
        }

        string sql = @"UPDATE Users
                       SET PasswordHash = @Hash,
                           MustChangePassword = 0,
                           ActiveSessionToken = NULL
                       WHERE UserID = @ID AND IsActive = 1";

        int rows = DBHelper.ExecuteNonQuery(sql, new List<SqlParameter>
        {
            DBHelper.ParamString("@Hash", Helpers.HashPassword(newPassword), 256),
            DBHelper.ParamInt("@ID", userId)
        });

        if (rows > 0)
        {
            AuditLogger.Log("PASSWORD_CHANGED", "Success", "User changed password after current-password verification.", userId, email);
            errorMessage = null;
            return true;
        }

        errorMessage = "Password could not be updated.";
        return false;
    }

    public override string ResetPassword(string username, string answer)
    {
        throw new NotSupportedException("Direct unauthenticated password reset is disabled. Use token-verified password reset.");
    }

    public string CreatePasswordResetToken(string email, string requestIp)
    {
        string normalisedEmail = NormalizeEmail(email);
        if (string.IsNullOrWhiteSpace(normalisedEmail))
            return null;

        object userIdObj = DBHelper.ExecuteScalar(
            "SELECT UserID FROM Users WHERE Email = @Email AND IsActive = 1",
            new List<SqlParameter> { DBHelper.ParamString("@Email", normalisedEmail, 150) });

        if (userIdObj == null || userIdObj == DBNull.Value)
        {
            AuditLogger.Log("PASSWORD_RESET_REQUESTED", "Ignored", "Password reset requested for unknown or inactive email.", null, normalisedEmail);
            return null;
        }

        int userId = Convert.ToInt32(userIdObj);

        // Invalidate any previous unused tokens for this user
        DBHelper.ExecuteNonQuery(
            "UPDATE PasswordResetTokens SET UsedAtUtc = GETUTCDATE() WHERE UserID = @UserID AND UsedAtUtc IS NULL",
            new List<SqlParameter> { DBHelper.ParamInt("@UserID", userId) });

        // Generate 32 cryptographically random bytes (256 bits of entropy)
        string rawToken = GenerateSecureHexToken(32);
        string tokenHash = ComputeTokenHash(rawToken);
        DateTime expiresAtUtc = DateTime.UtcNow.AddMinutes(15);

        DBHelper.ExecuteNonQuery(
            "INSERT INTO PasswordResetTokens (UserID, TokenHash, ExpiresAtUtc, RequestIP) VALUES (@UserID, @TokenHash, @ExpiresAtUtc, @RequestIP)",
            new List<SqlParameter>
            {
                DBHelper.ParamInt("@UserID", userId),
                DBHelper.ParamString("@TokenHash", tokenHash, 64),
                DBHelper.Param("@ExpiresAtUtc", expiresAtUtc),
                DBHelper.ParamString("@RequestIP", requestIp, 45)
            });

        AuditLogger.Log("PASSWORD_RESET_REQUESTED", "Success", "Issued 15-minute out-of-band password reset token.", userId, normalisedEmail);
        return rawToken;
    }

    /// <summary>Checks whether a raw reset token exists, belongs to an active user, is unused, and has not expired.</summary>
    public bool ValidatePasswordResetToken(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Length != 64)
            return false;

        string tokenHash = ComputeTokenHash(rawToken.Trim());

        string sql = @"SELECT COUNT(*)
                       FROM PasswordResetTokens PRT
                       INNER JOIN Users U ON U.UserID = PRT.UserID
                       WHERE PRT.TokenHash = @TokenHash
                         AND PRT.UsedAtUtc IS NULL
                         AND PRT.ExpiresAtUtc > GETUTCDATE()
                         AND U.IsActive = 1";

        int count = Convert.ToInt32(DBHelper.ExecuteScalar(
            sql,
            new List<SqlParameter> { DBHelper.ParamString("@TokenHash", tokenHash, 64) }));

        return count > 0;
    }

    /// <summary>Atomically consumes a valid reset token, enforces password policy, revokes active sessions, and sets the new password.</summary>
    public bool CompletePasswordReset(string rawToken, string newPassword)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Length != 64)
            return false;

        string policyError;
        if (!Helpers.ValidatePasswordPolicy(newPassword, out policyError))
            return false;

        string tokenHash = ComputeTokenHash(rawToken.Trim());
        string newPasswordHash = Helpers.HashPassword(newPassword);

        using (SqlConnection conn = DBHelper.GetConnection())
        using (SqlTransaction tx = conn.BeginTransaction())
        {
            try
            {
                // 1. Atomically mark token as used and retrieve its UserID
                string consumeSql = @"UPDATE PasswordResetTokens
                                      SET UsedAtUtc = GETUTCDATE()
                                      OUTPUT INSERTED.UserID
                                      WHERE TokenHash = @TokenHash
                                        AND UsedAtUtc IS NULL
                                        AND ExpiresAtUtc > GETUTCDATE()";

                object userIdObj;
                using (SqlCommand consumeCmd = new SqlCommand(consumeSql, conn, tx))
                {
                    consumeCmd.Parameters.Add(DBHelper.ParamString("@TokenHash", tokenHash, 64));
                    userIdObj = consumeCmd.ExecuteScalar();
                }

                if (userIdObj == null || userIdObj == DBNull.Value)
                {
                    tx.Rollback();
                    AuditLogger.Log("PASSWORD_RESET_INVALID_TOKEN", "Blocked", "Attempted password reset completion with invalid, expired, or already-used token.");
                    return false;
                }

                int userId = Convert.ToInt32(userIdObj);

                // 2. Update password, clear forced-change/lockout flags, and revoke existing sessions
                string updateSql = @"UPDATE Users
                                     SET PasswordHash = @Hash,
                                         MustChangePassword = 0,
                                         FailedLoginCount = 0,
                                         FailedLoginWindowStartUtc = NULL,
                                         LockoutEndUtc = NULL,
                                         ActiveSessionToken = NULL
                                     WHERE UserID = @UserID AND IsActive = 1";
                int rows;
                using (SqlCommand updateCmd = new SqlCommand(updateSql, conn, tx))
                {
                    updateCmd.Parameters.Add(DBHelper.ParamString("@Hash", newPasswordHash, 256));
                    updateCmd.Parameters.Add(DBHelper.ParamInt("@UserID", userId));
                    rows = updateCmd.ExecuteNonQuery();
                }

                if (rows == 0)
                {
                    tx.Rollback();
                    return false;
                }

                tx.Commit();
                AuditLogger.Log("PASSWORD_RESET_COMPLETED", "Success", "Password reset completed via verified single-use token; active sessions revoked.", userId, null);
                return true;
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
    }

    public override bool UnlockUser(string userName)
    {
        string email = NormalizeEmail(userName);
        if (string.IsNullOrEmpty(email))
            return false;

        int rows = DBHelper.ExecuteNonQuery(
            @"UPDATE Users
              SET FailedLoginCount = 0,
                  FailedLoginWindowStartUtc = NULL,
                  LockoutEndUtc = NULL
              WHERE Email = @Email",
            new List<SqlParameter> { DBHelper.ParamString("@Email", email, 150) });

        if (rows > 0)
        {
            AuditLogger.Log("ADMIN_USER_UNLOCKED", "Success", "Unlocked user account: " + email);
        }
        return rows > 0;
    }

    private static string GenerateSecureHexToken(int byteLength)
    {
        return Helpers.GenerateSecureHex(byteLength);
    }

    private static string ComputeTokenHash(string rawToken)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(rawToken));
            System.Text.StringBuilder sb = new System.Text.StringBuilder(64);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2"));
            }
            return sb.ToString();
        }
    }

    public override MembershipUser GetUser(string username, bool userIsOnline)
    {
        DataTable dt = DBHelper.ExecuteQuery(
            "SELECT UserID, FullName, Email, IsActive, LockoutEndUtc, DateRegistered FROM Users WHERE Email = @Email",
            new List<SqlParameter> { DBHelper.ParamString("@Email", NormalizeEmail(username), 150) });

        if (dt.Rows.Count == 0)
            return null;

        DataRow row = dt.Rows[0];
        bool isLocked = row["LockoutEndUtc"] != DBNull.Value && Convert.ToDateTime(row["LockoutEndUtc"]) > DateTime.UtcNow;
        return BuildMembershipUser(
            Convert.ToInt32(row["UserID"]),
            row["FullName"].ToString(),
            row["Email"].ToString(),
            Convert.ToBoolean(row["IsActive"]),
            isLocked,
            Convert.ToDateTime(row["DateRegistered"]));
    }

    public override MembershipUser GetUser(object providerUserKey, bool userIsOnline)
    {
        int userId;
        if (providerUserKey == null || !int.TryParse(providerUserKey.ToString(), out userId))
            return null;

        DataTable dt = DBHelper.ExecuteQuery(
            "SELECT UserID, FullName, Email, IsActive, LockoutEndUtc, DateRegistered FROM Users WHERE UserID = @ID",
            new List<SqlParameter> { DBHelper.ParamInt("@ID", userId) });

        if (dt.Rows.Count == 0)
            return null;

        DataRow row = dt.Rows[0];
        bool isLocked = row["LockoutEndUtc"] != DBNull.Value && Convert.ToDateTime(row["LockoutEndUtc"]) > DateTime.UtcNow;
        return BuildMembershipUser(
            Convert.ToInt32(row["UserID"]),
            row["FullName"].ToString(),
            row["Email"].ToString(),
            Convert.ToBoolean(row["IsActive"]),
            isLocked,
            Convert.ToDateTime(row["DateRegistered"]));
    }

    public override string GetUserNameByEmail(string email)
    {
        object result = DBHelper.ExecuteScalar(
            "SELECT Email FROM Users WHERE Email = @Email",
            new List<SqlParameter> { DBHelper.ParamString("@Email", NormalizeEmail(email), 150) });

        return result == null ? null : result.ToString();
    }

    private bool SetPassword(string username, string newPassword)
    {
        string sql = @"UPDATE Users
                       SET PasswordHash = @Hash,
                           MustChangePassword = 0,
                           ActiveSessionToken = NULL
                       WHERE Email = @Email AND IsActive = 1";
        int rows = DBHelper.ExecuteNonQuery(sql, new List<SqlParameter>
        {
            DBHelper.ParamString("@Hash", Helpers.HashPassword(newPassword), 256),
            DBHelper.ParamString("@Email", NormalizeEmail(username), 150)
        });
        return rows > 0;
    }

    private static string NormalizeEmail(string email)
    {
        return (email ?? string.Empty).Trim().ToLowerInvariant();
    }

    private MembershipUser BuildMembershipUser(int userId, string fullName, string email, bool isApproved, bool isLockedOut, DateTime created)
    {
        return new MembershipUser(
            Name,
            email,
            userId,
            email,
            string.Empty,
            fullName,
            isApproved,
            isLockedOut,
            created,
            DateTime.Now,
            DateTime.Now,
            DateTime.MinValue,
            DateTime.MinValue);
    }

    public override bool DeleteUser(string username, bool deleteAllRelatedData) { throw new NotSupportedException(); }
    public override MembershipUserCollection FindUsersByEmail(string emailToMatch, int pageIndex, int pageSize, out int totalRecords) { throw new NotSupportedException(); }
    public override MembershipUserCollection FindUsersByName(string usernameToMatch, int pageIndex, int pageSize, out int totalRecords) { throw new NotSupportedException(); }
    public override MembershipUserCollection GetAllUsers(int pageIndex, int pageSize, out int totalRecords) { throw new NotSupportedException(); }
    public override int GetNumberOfUsersOnline() { return 0; }
    public override string GetPassword(string username, string answer) { throw new NotSupportedException(); }
    public override bool ChangePasswordQuestionAndAnswer(string username, string password, string newPasswordQuestion, string newPasswordAnswer) { return false; }
    public override void UpdateUser(MembershipUser user) { throw new NotSupportedException(); }
}
