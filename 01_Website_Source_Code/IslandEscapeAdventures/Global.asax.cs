using System;
using System.Configuration;
using System.Security.Principal;
using System.Web;
using System.Web.Security;

public partial class Global : HttpApplication
{
    protected void Application_Start(object sender, EventArgs e)
    {
        // Application startup
    }

    protected void Application_BeginRequest(object sender, EventArgs e)
    {
        // Enforce HTTPS redirection in deployed/non-local environments or when HttpsPort is configured (V10)
        if (!Request.IsSecureConnection)
        {
            string httpsPort = ConfigurationManager.AppSettings["HttpsPort"];
            bool forceLocalHttps = string.Equals(ConfigurationManager.AppSettings["ForceLocalHttps"], "true", StringComparison.OrdinalIgnoreCase);

            if (!Request.IsLocal || forceLocalHttps || !string.IsNullOrWhiteSpace(httpsPort))
            {
                UriBuilder secureUrl = new UriBuilder(Request.Url);
                secureUrl.Scheme = Uri.UriSchemeHttps;
                int parsedPort;
                if (!string.IsNullOrWhiteSpace(httpsPort) && int.TryParse(httpsPort, out parsedPort))
                {
                    secureUrl.Port = parsedPort;
                }
                else
                {
                    secureUrl.Port = 443;
                }
                Response.RedirectPermanent(secureUrl.Uri.AbsoluteUri, true);
            }
        }
    }

    protected void Application_PreSendRequestHeaders(object sender, EventArgs e)
    {
        // Strip server/technology version headers as defense-in-depth (V10)
        try
        {
            Response.Headers.Remove("Server");
            Response.Headers.Remove("X-AspNet-Version");
            Response.Headers.Remove("X-Powered-By");
        }
        catch (PlatformNotSupportedException)
        {
            // Classic pipeline fallback
        }
    }

    protected void Application_PostAuthenticateRequest(object sender, EventArgs e)
    {
        HttpCookie authCookie = Request.Cookies[FormsAuthentication.FormsCookieName];
        if (authCookie == null || string.IsNullOrEmpty(authCookie.Value))
            return;

        FormsAuthenticationTicket ticket;
        try
        {
            ticket = FormsAuthentication.Decrypt(authCookie.Value);
        }
        catch
        {
            return;
        }

        if (ticket == null || ticket.Expired || string.IsNullOrEmpty(ticket.UserData))
            return;

        // ticket.UserData format is "Role|SessionToken" (V06)
        int sepIndex = ticket.UserData.IndexOf('|');
        if (sepIndex <= 0)
            return;

        string roleSegment = ticket.UserData.Substring(0, sepIndex);
        string[] roles = roleSegment.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        HttpContext.Current.User = new GenericPrincipal(new FormsIdentity(ticket), roles);
    }

    protected void Application_AcquireRequestState(object sender, EventArgs e)
    {
        // Once Session state is attached, verify that any Forms ticket still matches an active,
        // unrevoked DB session token and automatically re-hydrate Session if InProc recycled (V06/V14)
        if (HttpContext.Current != null &&
            HttpContext.Current.User != null &&
            HttpContext.Current.User.Identity != null &&
            HttpContext.Current.User.Identity.IsAuthenticated)
        {
            if (!Helpers.IsLoggedIn())
            {
                HttpContext.Current.User = new GenericPrincipal(new GenericIdentity(string.Empty), new string[0]);
            }
        }
    }

    protected void Session_End(object sender, EventArgs e)
    {
        // Session expired - cart and in-memory session state cleared automatically.
    }

    protected void Application_Error(object sender, EventArgs e)
    {
        // Persist all unhandled exceptions and request-validation attacks to the security audit log (V12)
        Exception ex = Server.GetLastError();
        if (ex == null)
            return;

        Exception baseEx = ex.GetBaseException();
        bool isRequestValidation = (ex is HttpRequestValidationException) || (baseEx is HttpRequestValidationException);

        string eventType = isRequestValidation ? "REQUEST_VALIDATION_ERROR" : "APPLICATION_ERROR";
        string outcome = isRequestValidation ? "Blocked" : "Error";
        string summary = (baseEx != null ? baseEx.GetType().Name + ": " + baseEx.Message : ex.GetType().Name + ": " + ex.Message);

        AuditLogger.Log(eventType, outcome, summary);
    }
}
