using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Security;
using System.Web.SessionState;
using System.Web.UI;

/// <summary>
/// Central security and utility methods used across Island Escape Adventures.
/// Implements PBKDF2-HMAC-SHA256 hashing (V04), strong password policy validation (V03),
/// server-side revocable sessions with rotation and automatic re-hydration (V06/V14),
/// ViewStateUserKey + synchronizer anti-CSRF protection (V08), safe local redirect checks (V09),
/// safe image URL validation (V07), and bounded checked cart operations (V05).
/// </summary>
public static class Helpers
{
    // -------------------------------------------------------
    // Password hashing & complexity policy (V03 / V04)
    // -------------------------------------------------------

    private const int Pbkdf2Iterations = 100000;
    private const int SaltSizeBytes = 16;
    private const int KeySizeBytes = 32;

    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 100;
    public const string PasswordPolicyRegex = @"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9]).{8,100}$";
    public const string PasswordPolicyMessage = "Password must be 8-100 characters and include at least one uppercase letter, one lowercase letter, one number, and one special character.";

    public const int MaxQuantityPerItem = 20;
    public const int MaxTotalCartItems = 100;

    private const string CartKey = "Cart";
    private const string CsrfSessionKey = "CsrfToken";
    private const string CsrfFormFieldName = "__RequestVerificationToken";
    private const string ContextResolvedFlag = "__AuthUserResolved";
    private const string ContextAuthUserKey = "__AuthUser";

    private sealed class AuthenticatedUserInfo
    {
        public int UserID;
        public string FullName;
        public string Email;
        public string Role;
        public bool MustChangePassword;
        public string SessionToken;
    }

    /// <summary>Hashes a plaintext password with a random 128-bit salt and 100,000 PBKDF2-HMAC-SHA256 iterations (V04).</summary>
    public static string HashPassword(string plainText)
    {
        if (plainText == null)
            throw new ArgumentNullException("plainText");

        byte[] salt = new byte[SaltSizeBytes];
        using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
        {
            rng.GetBytes(salt);
        }

        byte[] subkey;
        using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(plainText, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256))
        {
            subkey = pbkdf2.GetBytes(KeySizeBytes);
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            "PBKDF2$SHA256${0}${1}${2}",
            Pbkdf2Iterations,
            Convert.ToBase64String(salt),
            Convert.ToBase64String(subkey));
    }

    /// <summary>Verifies a plaintext password against a stored PBKDF2-HMAC-SHA256 hash in constant time (V04).</summary>
    public static bool VerifyPassword(string plainText, string storedHash)
    {
        if (plainText == null || string.IsNullOrWhiteSpace(storedHash))
            return false;

        string[] parts = storedHash.Split('$');
        if (parts.Length != 5 || parts[0] != "PBKDF2" || parts[1] != "SHA256")
            return false;

        int iterations;
        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out iterations) || iterations < 10000)
            return false;

        byte[] salt;
        byte[] expectedSubkey;
        try
        {
            salt = Convert.FromBase64String(parts[3]);
            expectedSubkey = Convert.FromBase64String(parts[4]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length < SaltSizeBytes || expectedSubkey.Length == 0)
            return false;

        byte[] actualSubkey;
        using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(plainText, salt, iterations, HashAlgorithmName.SHA256))
        {
            actualSubkey = pbkdf2.GetBytes(expectedSubkey.Length);
        }

        return FixedTimeEquals(actualSubkey, expectedSubkey);
    }

    /// <summary>Validates password length and complexity on the server (V03).</summary>
    public static bool ValidatePasswordPolicy(string password, out string errorMessage)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength || password.Length > MaxPasswordLength)
        {
            errorMessage = PasswordPolicyMessage;
            return false;
        }

        if (!Regex.IsMatch(password, PasswordPolicyRegex))
        {
            errorMessage = PasswordPolicyMessage;
            return false;
        }

        errorMessage = null;
        return true;
    }

    /// <summary>Constant-time byte array comparison to prevent timing side-channel leaks (V04/V11).</summary>
    public static bool FixedTimeEquals(byte[] a, byte[] b)
    {
        if (a == null || b == null)
            return false;

        int diff = a.Length ^ b.Length;
        int minLen = a.Length < b.Length ? a.Length : b.Length;
        for (int i = 0; i < minLen; i++)
        {
            diff |= a[i] ^ b[i];
        }
        return diff == 0;
    }

    private static bool FixedTimeEqualsString(string a, string b)
    {
        if (a == null || b == null)
            return false;

        return FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }

    public static string GenerateSecureHex(int byteLength)
    {
        byte[] bytes = new byte[byteLength];
        using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
        {
            rng.GetBytes(bytes);
        }

        StringBuilder sb = new StringBuilder(byteLength * 2);
        for (int i = 0; i < bytes.Length; i++)
        {
            sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    // -------------------------------------------------------
    // Session & FormsAuthentication lifecycle (V02 / V06 / V14)
    // -------------------------------------------------------

    /// <summary>
    /// Issues a server-revocable FormsAuthentication cookie with HttpOnly, Secure, and SameSite=Lax,
    /// rotates ASP.NET_SessionId to prevent session fixation, and binds the ticket to Users.ActiveSessionToken.
    /// </summary>
    public static void IssueAuthenticatedSession(
        int userId,
        string email,
        string fullName,
        string role,
        bool mustChangePassword,
        bool persistent,
        bool rotateSessionId)
    {
        HttpContext ctx = HttpContext.Current;
        if (ctx == null)
            return;

        string normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        string sessionToken = GenerateSecureHex(32);

        DBHelper.ExecuteNonQuery(
            "UPDATE Users SET ActiveSessionToken = @Token WHERE UserID = @ID AND IsActive = 1",
            new List<SqlParameter>
            {
                DBHelper.ParamString("@Token", sessionToken, 64),
                DBHelper.ParamInt("@ID", userId)
            });

        if (rotateSessionId)
        {
            RotateSessionId(ctx);
        }
        else if (ctx.Session != null)
        {
            ctx.Session["UserID"] = userId;
            ctx.Session["UserName"] = fullName;
            ctx.Session["UserEmail"] = normalizedEmail;
            ctx.Session["Role"] = role;
            ctx.Session["MustChangePassword"] = mustChangePassword;
            ctx.Session["SessionToken"] = sessionToken;
        }

        DateTime issueTime = DateTime.Now;
        DateTime expiration = persistent ? issueTime.AddDays(7) : issueTime.AddMinutes(30);
        string userData = role + "|" + sessionToken;

        FormsAuthenticationTicket ticket = new FormsAuthenticationTicket(
            1,
            normalizedEmail,
            issueTime,
            expiration,
            persistent,
            userData,
            FormsAuthentication.FormsCookiePath);

        string encryptedTicket = FormsAuthentication.Encrypt(ticket);
        HttpCookie authCookie = new HttpCookie(FormsAuthentication.FormsCookieName, encryptedTicket);
        authCookie.HttpOnly = true;
        authCookie.Secure = true;
        authCookie.SameSite = SameSiteMode.Lax;
        authCookie.Path = FormsAuthentication.FormsCookiePath;
        if (persistent)
        {
            authCookie.Expires = expiration;
        }

        ctx.Response.Cookies.Remove(FormsAuthentication.FormsCookieName);
        ctx.Response.Cookies.Add(authCookie);

        AuthenticatedUserInfo info = new AuthenticatedUserInfo
        {
            UserID = userId,
            FullName = fullName,
            Email = normalizedEmail,
            Role = role,
            MustChangePassword = mustChangePassword,
            SessionToken = sessionToken
        };
        ctx.Items[ContextResolvedFlag] = true;
        ctx.Items[ContextAuthUserKey] = info;
    }

    private static void RotateSessionId(HttpContext ctx)
    {
        if (ctx.Session != null)
        {
            ctx.Session.Clear();
            ctx.Session.Abandon();
        }

        SessionIDManager manager = new SessionIDManager();
        string newSessionId = manager.CreateSessionID(ctx);
        bool redirected;
        bool cookieAdded;
        manager.SaveSessionID(ctx, newSessionId, out redirected, out cookieAdded);
    }

    public static void SetSession(string key, object value)
    {
        if (HttpContext.Current != null && HttpContext.Current.Session != null)
        {
            HttpContext.Current.Session[key] = value;
        }
    }

    public static object GetSession(string key)
    {
        if (HttpContext.Current != null && HttpContext.Current.Session != null)
        {
            return HttpContext.Current.Session[key];
        }
        return null;
    }

    /// <summary>Revokes the server-side session token, destroys ASP.NET session state, and expires auth cookies (V06).</summary>
    public static void ClearSession()
    {
        HttpContext ctx = HttpContext.Current;
        int? currentUserId = null;
        string currentEmail = null;

        if (ctx != null)
        {
            AuthenticatedUserInfo current = ctx.Items[ContextAuthUserKey] as AuthenticatedUserInfo;
            if (current != null)
            {
                currentUserId = current.UserID;
                currentEmail = current.Email;
            }
            else if (ctx.Session != null && ctx.Session["UserID"] is int)
            {
                currentUserId = (int)ctx.Session["UserID"];
                currentEmail = ctx.Session["UserEmail"] as string;
            }
            else if (ctx.User != null && ctx.User.Identity != null && ctx.User.Identity.IsAuthenticated)
            {
                currentEmail = ctx.User.Identity.Name;
            }
        }

        if (currentUserId.HasValue && currentUserId.Value > 0)
        {
            DBHelper.ExecuteNonQuery(
                "UPDATE Users SET ActiveSessionToken = NULL WHERE UserID = @ID",
                new List<SqlParameter> { DBHelper.ParamInt("@ID", currentUserId.Value) });
        }
        else if (!string.IsNullOrWhiteSpace(currentEmail))
        {
            DBHelper.ExecuteNonQuery(
                "UPDATE Users SET ActiveSessionToken = NULL WHERE Email = @Email",
                new List<SqlParameter> { DBHelper.ParamString("@Email", currentEmail.Trim().ToLowerInvariant(), 150) });
        }

        if (currentUserId.HasValue || !string.IsNullOrEmpty(currentEmail))
        {
            AuditLogger.Log("LOGOUT", "Success", "User signed out and server-side session token revoked.", currentUserId, currentEmail);
        }

        if (ctx != null)
        {
            if (ctx.Session != null)
            {
                ctx.Session.Clear();
                ctx.Session.Abandon();
            }

            FormsAuthentication.SignOut();
            ExpireCookie(ctx, FormsAuthentication.FormsCookieName, FormsAuthentication.FormsCookiePath);
            ExpireCookie(ctx, "ASP.NET_SessionId", "/");
            ExpireCookie(ctx, ".IslandEscapeRoles", "/");

            ctx.Items[ContextResolvedFlag] = true;
            ctx.Items[ContextAuthUserKey] = null;
        }
    }

    private static void ExpireCookie(HttpContext ctx, string cookieName, string path)
    {
        HttpCookie expired = new HttpCookie(cookieName, string.Empty);
        expired.HttpOnly = true;
        expired.Secure = true;
        expired.SameSite = SameSiteMode.Lax;
        expired.Path = string.IsNullOrEmpty(path) ? "/" : path;
        expired.Expires = DateTime.UtcNow.AddYears(-1);
        ctx.Response.Cookies.Remove(cookieName);
        ctx.Response.Cookies.Add(expired);
    }

    private static AuthenticatedUserInfo ResolveAuthenticatedUser()
    {
        HttpContext ctx = HttpContext.Current;
        if (ctx == null)
            return null;

        if (ctx.Items.Contains(ContextResolvedFlag))
        {
            return ctx.Items[ContextAuthUserKey] as AuthenticatedUserInfo;
        }

        ctx.Items[ContextResolvedFlag] = true;
        ctx.Items[ContextAuthUserKey] = null;

        FormsAuthenticationTicket ticket = ExtractValidFormsTicket(ctx);
        if (ticket == null || string.IsNullOrWhiteSpace(ticket.Name) || string.IsNullOrWhiteSpace(ticket.UserData))
            return null;

        int sepIndex = ticket.UserData.IndexOf('|');
        if (sepIndex <= 0 || sepIndex >= ticket.UserData.Length - 1)
        {
            // Reject legacy tickets lacking a server-revocable session token
            ExpireCookie(ctx, FormsAuthentication.FormsCookieName, FormsAuthentication.FormsCookiePath);
            return null;
        }

        string ticketToken = ticket.UserData.Substring(sepIndex + 1);
        string email = ticket.Name.Trim().ToLowerInvariant();

        DataTable dt = DBHelper.ExecuteQuery(
            "SELECT UserID, FullName, Email, Role, IsActive, MustChangePassword, ActiveSessionToken FROM Users WHERE Email = @Email",
            new List<SqlParameter> { DBHelper.ParamString("@Email", email, 150) });

        if (dt.Rows.Count == 0)
        {
            ExpireCookie(ctx, FormsAuthentication.FormsCookieName, FormsAuthentication.FormsCookiePath);
            return null;
        }

        DataRow row = dt.Rows[0];
        bool isActive = Convert.ToBoolean(row["IsActive"]);
        string dbToken = row["ActiveSessionToken"] == DBNull.Value ? null : row["ActiveSessionToken"].ToString();

        if (!isActive || string.IsNullOrEmpty(dbToken) || !FixedTimeEqualsString(dbToken, ticketToken))
        {
            // Ticket was logged out, superseded, or belongs to a deactivated account (V06)
            if (ctx.Session != null)
            {
                ctx.Session.Clear();
            }
            ExpireCookie(ctx, FormsAuthentication.FormsCookieName, FormsAuthentication.FormsCookiePath);
            AuditLogger.Log(
                "SESSION_REVOKED_REPLAY",
                "Blocked",
                "Rejected revoked, superseded, or deactivated authentication ticket.",
                Convert.ToInt32(row["UserID"]),
                email);
            return null;
        }

        AuthenticatedUserInfo info = new AuthenticatedUserInfo
        {
            UserID = Convert.ToInt32(row["UserID"]),
            FullName = row["FullName"].ToString(),
            Email = row["Email"].ToString(),
            Role = row["Role"].ToString(),
            MustChangePassword = row["MustChangePassword"] != DBNull.Value && Convert.ToBoolean(row["MustChangePassword"]),
            SessionToken = dbToken
        };

        // Re-hydrate ASP.NET Session automatically if InProc session recycled (fixes V14 NullReferenceException)
        if (ctx.Session != null)
        {
            ctx.Session["UserID"] = info.UserID;
            ctx.Session["UserName"] = info.FullName;
            ctx.Session["UserEmail"] = info.Email;
            ctx.Session["Role"] = info.Role;
            ctx.Session["MustChangePassword"] = info.MustChangePassword;
            ctx.Session["SessionToken"] = info.SessionToken;
        }

        ctx.Items[ContextAuthUserKey] = info;
        return info;
    }

    private static FormsAuthenticationTicket ExtractValidFormsTicket(HttpContext ctx)
    {
        if (ctx.User != null)
        {
            FormsIdentity formsId = ctx.User.Identity as FormsIdentity;
            if (formsId != null && formsId.Ticket != null && !formsId.Ticket.Expired)
            {
                return formsId.Ticket;
            }
        }

        if (ctx.Request == null)
            return null;

        HttpCookie authCookie = ctx.Request.Cookies[FormsAuthentication.FormsCookieName];
        if (authCookie == null || string.IsNullOrEmpty(authCookie.Value))
            return null;

        try
        {
            FormsAuthenticationTicket ticket = FormsAuthentication.Decrypt(authCookie.Value);
            if (ticket != null && !ticket.Expired)
            {
                return ticket;
            }
        }
        catch
        {
            // Corrupted or tampered cookie
        }

        return null;
    }

    /// <summary>Returns true if a user holds an active, unrevoked authenticated session (V06/V14).</summary>
    public static bool IsLoggedIn()
    {
        return ResolveAuthenticatedUser() != null;
    }

    /// <summary>Returns true if the logged-in user is an active Admin (V06/V14).</summary>
    public static bool IsAdmin()
    {
        AuthenticatedUserInfo info = ResolveAuthenticatedUser();
        return info != null && string.Equals(info.Role, "Admin", StringComparison.Ordinal);
    }

    public static int GetUserID()
    {
        AuthenticatedUserInfo info = ResolveAuthenticatedUser();
        return info != null ? info.UserID : 0;
    }

    public static string GetUserName()
    {
        AuthenticatedUserInfo info = ResolveAuthenticatedUser();
        return info != null ? info.FullName : string.Empty;
    }

    public static string GetUserEmail()
    {
        AuthenticatedUserInfo info = ResolveAuthenticatedUser();
        return info != null ? info.Email : string.Empty;
    }

    public static string GetRole()
    {
        AuthenticatedUserInfo info = ResolveAuthenticatedUser();
        return info != null ? info.Role : string.Empty;
    }

    public static bool MustChangePassword()
    {
        AuthenticatedUserInfo info = ResolveAuthenticatedUser();
        return info != null && info.MustChangePassword;
    }

    // -------------------------------------------------------
    // Anti-CSRF protection (V08)
    // -------------------------------------------------------

    /// <summary>
    /// Binds ViewState MAC to the user's unique session token (Page.ViewStateUserKey)
    /// and enforces a per-session hidden synchronizer token (__RequestVerificationToken) on every postback.
    /// Must be invoked during MasterPage/Page Init.
    /// </summary>
    public static void ApplyAntiCsrf(Page page)
    {
        if (page == null)
            return;

        HttpContext ctx = HttpContext.Current;
        if (ctx == null || ctx.Session == null)
            return;

        string csrfToken = ctx.Session[CsrfSessionKey] as string;
        if (string.IsNullOrEmpty(csrfToken))
        {
            csrfToken = GenerateSecureHex(32);
            ctx.Session[CsrfSessionKey] = csrfToken;
        }

        // Tie ASP.NET ViewState & EventValidation MAC directly to this user's session (V08)
        page.ViewStateUserKey = csrfToken;

        // Validate synchronizer hidden field on every postback
        if (page.IsPostBack)
        {
            string submittedToken = page.Request.Form[CsrfFormFieldName];
            if (string.IsNullOrEmpty(submittedToken) || !FixedTimeEqualsString(submittedToken, csrfToken))
            {
                AuditLogger.Log("CSRF_VALIDATION_FAILED", "Blocked", "Missing or invalid anti-CSRF token on postback.");
                ctx.Response.StatusCode = 403;
                ctx.Response.StatusDescription = "Forbidden";
                ctx.Response.Write("Invalid or expired form security token. Please reload the page and try again.");
                ctx.Response.End();
                return;
            }
        }

        page.PreRender += delegate(object sender, EventArgs e)
        {
            Page p = sender as Page;
            if (p != null && p.Form != null)
            {
                p.ClientScript.RegisterHiddenField(CsrfFormFieldName, csrfToken);
            }
        };
    }

    // -------------------------------------------------------
    // Safe URL & Image helpers (V07 / V09)
    // -------------------------------------------------------

    /// <summary>Validates that a returnUrl points strictly to a local relative path on this application (V09).</summary>
    public static bool IsSafeLocalUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        string trimmed = url.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (char.IsControl(trimmed[i]))
                return false;
        }

        if (trimmed.StartsWith("~/", StringComparison.Ordinal))
        {
            if (trimmed.Length == 2)
                return true;
            return trimmed[2] != '/' && trimmed[2] != '\\';
        }

        if (trimmed[0] == '/')
        {
            if (trimmed.Length == 1)
                return true;
            return trimmed[1] != '/' && trimmed[1] != '\\';
        }

        return false;
    }

    /// <summary>Validates and normalizes package image paths so attribute/URI XSS payloads cannot render (V07).</summary>
    public static string SanitizeImageUrl(object rawUrlObj)
    {
        const string fallback = "images/packages/default-package.jpg";
        if (rawUrlObj == null || rawUrlObj == DBNull.Value)
            return fallback;

        string url = rawUrlObj.ToString().Trim();
        if (string.IsNullOrEmpty(url))
            return fallback;

        // Reject characters used for HTML attribute breakout or script schemes
        if (url.IndexOfAny(new char[] { '\'', '"', '<', '>', '`', '\r', '\n', '\\' }) >= 0)
            return fallback;

        // Allow strictly safe relative paths or explicit https:// image URLs
        if (Regex.IsMatch(url, @"^[A-Za-z0-9_\-./]+$"))
        {
            if (url.Contains(".."))
                return fallback;
            return url.TrimStart('/');
        }

        Uri parsed;
        if (Uri.TryCreate(url, UriKind.Absolute, out parsed) &&
            string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return parsed.AbsoluteUri;
        }

        return fallback;
    }

    // -------------------------------------------------------
    // Cart helpers with strict bounds & checked arithmetic (V05)
    // -------------------------------------------------------

    public static Dictionary<int, int> GetCart()
    {
        if (HttpContext.Current.Session[CartKey] == null)
            HttpContext.Current.Session[CartKey] = new Dictionary<int, int>();

        return (Dictionary<int, int>)HttpContext.Current.Session[CartKey];
    }

    public static bool TryAddToCart(int packageId, int qty, out string errorMessage)
    {
        if (packageId <= 0)
        {
            errorMessage = "Invalid package selected.";
            return false;
        }

        if (qty < 1 || qty > MaxQuantityPerItem)
        {
            errorMessage = "Quantity must be between 1 and " + MaxQuantityPerItem + ".";
            return false;
        }

        Dictionary<int, int> cart = GetCart();
        int existing = cart.ContainsKey(packageId) ? cart[packageId] : 0;
        int updated;
        try
        {
            updated = checked(existing + qty);
        }
        catch (OverflowException)
        {
            errorMessage = "Maximum quantity of " + MaxQuantityPerItem + " per package exceeded.";
            return false;
        }

        if (updated > MaxQuantityPerItem)
        {
            errorMessage = "You can book at most " + MaxQuantityPerItem + " of the same package per order.";
            return false;
        }

        int currentTotal = GetCartCount();
        if (checked(currentTotal + qty) > MaxTotalCartItems)
        {
            errorMessage = "Cart limit of " + MaxTotalCartItems + " total items reached.";
            return false;
        }

        cart[packageId] = updated;
        errorMessage = null;
        return true;
    }

    public static void AddToCart(int packageId, int qty = 1)
    {
        string ignored;
        TryAddToCart(packageId, qty, out ignored);
    }

    public static void RemoveFromCart(int packageId)
    {
        Dictionary<int, int> cart = GetCart();
        if (cart.ContainsKey(packageId))
            cart.Remove(packageId);
    }

    public static bool TryUpdateCartQty(int packageId, int qty, out string errorMessage)
    {
        if (qty == 0)
        {
            RemoveFromCart(packageId);
            errorMessage = null;
            return true;
        }

        if (qty < 0 || qty > MaxQuantityPerItem)
        {
            errorMessage = "Quantity must be between 1 and " + MaxQuantityPerItem + " (or 0 to remove).";
            return false;
        }

        Dictionary<int, int> cart = GetCart();
        int otherItemsTotal = 0;
        foreach (KeyValuePair<int, int> kvp in cart)
        {
            if (kvp.Key != packageId && kvp.Value > 0)
            {
                otherItemsTotal = checked(otherItemsTotal + kvp.Value);
            }
        }

        if (checked(otherItemsTotal + qty) > MaxTotalCartItems)
        {
            errorMessage = "Cart limit of " + MaxTotalCartItems + " total items reached.";
            return false;
        }

        cart[packageId] = qty;
        errorMessage = null;
        return true;
    }

    public static void UpdateCartQty(int packageId, int qty)
    {
        string ignored;
        TryUpdateCartQty(packageId, qty, out ignored);
    }

    public static int GetCartCount()
    {
        int total = 0;
        foreach (int qty in GetCart().Values)
        {
            if (qty > 0)
            {
                total = checked(total + qty);
            }
        }
        return total;
    }

    public static void ClearCart()
    {
        if (HttpContext.Current != null && HttpContext.Current.Session != null)
        {
            HttpContext.Current.Session[CartKey] = null;
        }
    }

    // -------------------------------------------------------
    // Formatting & navigation guards
    // -------------------------------------------------------

    /// <summary>Formats a decimal as Mauritian Rupees. E.g. Rs 1,200.00</summary>
    public static string FormatPrice(decimal amount)
    {
        return "Rs " + amount.ToString("N2");
    }

    /// <summary>Enforces authentication and mandatory first-login password change (V02/V06/V14).</summary>
    public static void RequireLogin(Page page, bool allowWhenPasswordChangeRequired = false)
    {
        if (!IsLoggedIn())
        {
            HttpContext.Current.Response.Redirect("~/Login.aspx?returnUrl=" +
                HttpUtility.UrlEncode(HttpContext.Current.Request.Url.PathAndQuery));
            return;
        }

        if (!allowWhenPasswordChangeRequired && MustChangePassword())
        {
            HttpContext.Current.Response.Redirect("~/Profile.aspx?forceChange=1");
        }
    }
}
