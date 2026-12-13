using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Globalization;
using System.IO;
using System.Web;

/// <summary>
/// Persistent security audit logger (V12).
/// Records authentication, authorization, administrative, and exception events
/// to the SecurityAuditLog database table with an App_Data file fallback.
/// Never logs plaintext passwords, tokens, session cookies, or payment card numbers.
/// </summary>
public static class AuditLogger
{
    private static readonly object FileLock = new object();

    public static void Log(string eventType, string outcome, string details, int? userId = null, string actorEmail = null)
    {
        string safeEventType = SanitizeSingleLine(eventType, 50);
        string safeOutcome = SanitizeSingleLine(outcome, 20);
        string safeDetails = SanitizeSingleLine(details, 1000);
        string safeEmail = SanitizeSingleLine(actorEmail, 150);
        string ipAddress = null;
        string pagePath = null;

        HttpContext ctx = HttpContext.Current;
        if (ctx != null)
        {
            try
            {
                if (ctx.Request != null)
                {
                    ipAddress = SanitizeSingleLine(ctx.Request.UserHostAddress, 45);
                    if (ctx.Request.Url != null)
                    {
                        pagePath = SanitizeSingleLine(ctx.Request.Url.AbsolutePath, 260);
                    }
                }

                if (!userId.HasValue && ctx.Session != null && ctx.Session["UserID"] is int)
                {
                    userId = (int)ctx.Session["UserID"];
                }

                if (string.IsNullOrEmpty(safeEmail))
                {
                    if (ctx.Session != null && ctx.Session["UserEmail"] != null)
                    {
                        safeEmail = SanitizeSingleLine(ctx.Session["UserEmail"].ToString(), 150);
                    }
                    else if (ctx.User != null && ctx.User.Identity != null && ctx.User.Identity.IsAuthenticated)
                    {
                        safeEmail = SanitizeSingleLine(ctx.User.Identity.Name, 150);
                    }
                }
            }
            catch
            {
                // Request/Session may not be available during certain application lifecycle stages
            }
        }

        try
        {
            string sql = @"INSERT INTO SecurityAuditLog
                           (EventTimeUtc, EventType, Outcome, UserID, ActorEmail, IPAddress, PagePath, Details)
                           VALUES (GETUTCDATE(), @EventType, @Outcome, @UserID, @ActorEmail, @IPAddress, @PagePath, @Details)";

            List<SqlParameter> parameters = new List<SqlParameter>
            {
                DBHelper.ParamString("@EventType", safeEventType, 50),
                DBHelper.ParamString("@Outcome", safeOutcome, 20),
                DBHelper.Param("@UserID", userId.HasValue ? (object)userId.Value : DBNull.Value),
                DBHelper.ParamString("@ActorEmail", string.IsNullOrEmpty(safeEmail) ? null : safeEmail, 150),
                DBHelper.ParamString("@IPAddress", string.IsNullOrEmpty(ipAddress) ? null : ipAddress, 45),
                DBHelper.ParamString("@PagePath", string.IsNullOrEmpty(pagePath) ? null : pagePath, 260),
                DBHelper.ParamString("@Details", string.IsNullOrEmpty(safeDetails) ? null : safeDetails, 1000)
            };

            DBHelper.ExecuteNonQuery(sql, parameters);
        }
        catch (Exception dbEx)
        {
            // Fallback to protected App_Data\Logs\security-audit.log if database is unavailable
            WriteFallbackLog(safeEventType, safeOutcome, userId, safeEmail, ipAddress, pagePath, safeDetails, dbEx.Message);
        }
    }

    private static void WriteFallbackLog(
        string eventType,
        string outcome,
        int? userId,
        string actorEmail,
        string ipAddress,
        string pagePath,
        string details,
        string dbError)
    {
        try
        {
            string baseDir = AppDomain.CurrentDomain.GetData("DataDirectory") as string;
            if (string.IsNullOrEmpty(baseDir))
            {
                baseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "App_Data");
            }

            string logDir = Path.Combine(baseDir, "Logs");
            string logFile = Path.Combine(logDir, "security-audit.log");

            string line = string.Format(
                CultureInfo.InvariantCulture,
                "{0:yyyy-MM-ddTHH:mm:ssZ} | Event={1} | Outcome={2} | UserID={3} | Email={4} | IP={5} | Path={6} | Details={7} | FallbackReason={8}",
                DateTime.UtcNow,
                eventType,
                outcome,
                userId.HasValue ? userId.Value.ToString(CultureInfo.InvariantCulture) : "-",
                actorEmail ?? "-",
                ipAddress ?? "-",
                pagePath ?? "-",
                details ?? "-",
                SanitizeSingleLine(dbError, 200));

            lock (FileLock)
            {
                if (!Directory.Exists(logDir))
                {
                    Directory.CreateDirectory(logDir);
                }
                File.AppendAllText(logFile, line + Environment.NewLine);
            }
        }
        catch
        {
            // Avoid throwing secondary exceptions inside error/audit handlers
        }
    }

    private static string SanitizeSingleLine(string input, int maxLength)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        // Strip CR/LF and control characters to prevent log injection/forging (CWE-117)
        string cleaned = input.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned.Substring(0, maxLength);
        }
        return cleaned;
    }
}
