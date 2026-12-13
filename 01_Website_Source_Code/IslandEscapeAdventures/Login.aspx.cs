using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Web.Security;

public partial class Login : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (Helpers.IsLoggedIn())
        {
            if (Helpers.MustChangePassword())
            {
                Response.Redirect("~/Profile.aspx?forceChange=1");
                return;
            }
            Response.Redirect("~/Default.aspx");
        }
    }

    protected void btnLogin_Click(object sender, EventArgs e)
    {
        if (!Page.IsValid) return;

        string email = txtEmail.Text.Trim().ToLowerInvariant();
        string password = txtPassword.Text;

        // Validate credentials first through MembershipProvider (enforces V03 lockout, V04 PBKDF2,
        // and V11 constant-time anti-enumeration without revealing account existence or status)
        if (!Membership.ValidateUser(email, password))
        {
            lblError.Text = "Invalid email or password.";
            lblError.Visible = true;
            return;
        }

        string sql = "SELECT UserID, FullName, Role, MustChangePassword FROM Users WHERE Email = @Email AND IsActive = 1";
        List<SqlParameter> parameters = new List<SqlParameter> { DBHelper.ParamString("@Email", email, 150) };
        DataTable dt = DBHelper.ExecuteQuery(sql, parameters);

        if (dt.Rows.Count == 0)
        {
            lblError.Text = "Invalid email or password.";
            lblError.Visible = true;
            return;
        }

        DataRow row = dt.Rows[0];
        int userId = Convert.ToInt32(row["UserID"]);
        string fullName = row["FullName"].ToString();
        string role = row["Role"].ToString();
        bool mustChangePassword = row["MustChangePassword"] != DBNull.Value && Convert.ToBoolean(row["MustChangePassword"]);

        // Rotate ASP.NET_SessionId and issue HttpOnly + Secure + SameSite=Lax server-revocable auth ticket (V06)
        Helpers.IssueAuthenticatedSession(userId, email, fullName, role, mustChangePassword, chkRemember.Checked, true);
        AuditLogger.Log("LOGIN_SUCCESS", "Success", "User authenticated successfully (Role=" + role + ").", userId, email);

        // Enforce mandatory password change on first login for seeded/temporary credentials (V02)
        if (mustChangePassword)
        {
            Response.Redirect("~/Profile.aspx?forceChange=1");
            return;
        }

        string returnUrl = Request.QueryString["returnUrl"];

        if (role == "Admin")
        {
            Response.Redirect("~/Admin/Default.aspx");
        }
        else if (!string.IsNullOrEmpty(returnUrl))
        {
            // Validate returnUrl is strictly a local relative path to prevent open redirects (V09)
            if (Helpers.IsSafeLocalUrl(returnUrl))
            {
                Response.Redirect(returnUrl);
            }
            else
            {
                AuditLogger.Log("OPEN_REDIRECT_BLOCKED", "Blocked", "Rejected external or malformed login returnUrl.", userId, email);
                Response.Redirect("~/Default.aspx");
            }
        }
        else
        {
            Response.Redirect("~/Default.aspx");
        }
    }
}
