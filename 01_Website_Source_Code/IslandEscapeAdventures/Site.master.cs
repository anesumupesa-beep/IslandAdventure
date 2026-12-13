using System;
using System.Web;

public partial class Site : System.Web.UI.MasterPage
{
    protected void Page_Init(object sender, EventArgs e)
    {
        // Enforce Page.ViewStateUserKey and per-session anti-CSRF synchronizer token on all public forms (V08)
        Helpers.ApplyAntiCsrf(this.Page);
    }

    protected void Page_Load(object sender, EventArgs e)
    {
        string msg = Session["FlashMsg"] as string;
        string css = Session["FlashCss"] as string;

        if (!string.IsNullOrEmpty(msg))
        {
            pnlFlash.Visible = true;
            lblFlash.Text = HttpUtility.HtmlEncode(msg);
            lblFlash.CssClass = "alert d-block " + (css ?? "alert-info");
            Session.Remove("FlashMsg");
            Session.Remove("FlashCss");
        }
    }

    public static void SetFlash(string message, string cssClass = "alert-success")
    {
        HttpContext.Current.Session["FlashMsg"] = message;
        HttpContext.Current.Session["FlashCss"] = cssClass;
    }
}
