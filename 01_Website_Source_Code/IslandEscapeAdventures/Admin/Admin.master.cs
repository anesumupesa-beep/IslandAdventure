using System;
using System.Web;

public partial class Admin_AdminMaster : System.Web.UI.MasterPage
{
    protected void Page_Init(object sender, EventArgs e)
    {
        // Enforce Page.ViewStateUserKey and per-session anti-CSRF synchronizer token on all admin forms (V08)
        Helpers.ApplyAntiCsrf(this.Page);
    }

    protected void Page_Load(object sender, EventArgs e)
    {
        // Enforce admin-only access
        if (!Helpers.IsAdmin())
        {
            AuditLogger.Log("UNAUTHORIZED_ADMIN_ACCESS", "Blocked", "Non-admin or unauthenticated user attempted to access Admin area.");
            Response.Redirect("~/Login.aspx?returnUrl=" + Server.UrlEncode(Request.Url.PathAndQuery));
            return;
        }

        // Block Admin portal until mandatory initial password change is completed (V02)
        if (Helpers.MustChangePassword())
        {
            Response.Redirect("~/Profile.aspx?forceChange=1");
            return;
        }

        // HTML-encode display name to prevent Stored XSS in admin header (V07)
        lblAdminName.Text = HttpUtility.HtmlEncode(Helpers.GetUserName());

        // Flash messages
        string msg = Session["FlashMsg"] as string;
        string css = Session["FlashCss"] as string;
        if (!string.IsNullOrEmpty(msg))
        {
            pnlFlash.Visible = true;
            lblFlash.Text = HttpUtility.HtmlEncode(msg);
            lblFlash.CssClass = "alert d-block " + (css ?? "alert-success");
            Session.Remove("FlashMsg");
            Session.Remove("FlashCss");
        }
    }

    protected void lbtnAdminLogout_Click(object sender, EventArgs e)
    {
        Helpers.ClearSession();
        Response.Redirect("~/Login.aspx");
    }

    public static void SetFlash(string message, string cssClass = "alert-success")
    {
        HttpContext.Current.Session["FlashMsg"] = message;
        HttpContext.Current.Session["FlashCss"] = cssClass;
    }
}
