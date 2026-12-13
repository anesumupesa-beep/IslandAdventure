using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Web;
using System.Web.Security;
using System.Web.UI.WebControls;

public partial class UserProfile : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        // Allow access to Profile when MustChangePassword is active so user can complete the mandatory update (V02)
        Helpers.RequireLogin(this, true);

        bool mustChange = Helpers.MustChangePassword();
        pnlForceChangeWarning.Visible = mustChange || Request.QueryString["forceChange"] == "1";

        if (!IsPostBack)
        {
            if (mustChange)
            {
                fvProfile.ChangeMode(FormViewMode.Edit);
            }
            LoadProfile();
        }
    }

    private void LoadProfile()
    {
        string sql = "SELECT UserID, FullName, Email, Phone, Address, DateRegistered FROM Users WHERE UserID = @ID";
        List<SqlParameter> parameters = new List<SqlParameter> { DBHelper.ParamInt("@ID", Helpers.GetUserID()) };
        DataTable dt = DBHelper.ExecuteQuery(sql, parameters);

        fvProfile.DataSource = dt;
        fvProfile.DataBind();
    }

    protected void fvProfile_ModeChanging(object sender, FormViewModeEventArgs e)
    {
        if (Helpers.MustChangePassword() && e.NewMode == FormViewMode.ReadOnly)
        {
            lblError.Text = "Please change your initial password before leaving edit mode.";
            lblError.Visible = true;
            e.Cancel = true;
            return;
        }

        lblError.Visible = false;
        lblSuccess.Visible = false;
        fvProfile.ChangeMode(e.NewMode);
        LoadProfile();
    }

    protected void fvProfile_ItemUpdating(object sender, FormViewUpdateEventArgs e)
    {
        if (!Page.IsValid) return;

        lblError.Visible = false;
        lblSuccess.Visible = false;

        TextBox txtFullName          = (TextBox)fvProfile.FindControl("txtFullName");
        TextBox txtPhone             = (TextBox)fvProfile.FindControl("txtPhone");
        TextBox txtAddress           = (TextBox)fvProfile.FindControl("txtAddress");
        TextBox txtCurrentPassword   = (TextBox)fvProfile.FindControl("txtCurrentPassword");
        TextBox txtNewPassword       = (TextBox)fvProfile.FindControl("txtNewPassword");
        TextBox txtConfirmNewPassword = (TextBox)fvProfile.FindControl("txtConfirmNewPassword");

        int userId = Helpers.GetUserID();
        string email = Helpers.GetUserEmail();
        string role = Helpers.GetRole();
        bool mustChange = Helpers.MustChangePassword();
        string updatedFullName = txtFullName.Text.Trim();

        bool wantsPasswordChange = !string.IsNullOrEmpty(txtNewPassword.Text) ||
                                   (txtConfirmNewPassword != null && !string.IsNullOrEmpty(txtConfirmNewPassword.Text));

        if (mustChange && string.IsNullOrEmpty(txtNewPassword.Text))
        {
            lblError.Text = "You must enter and confirm a new password to complete your mandatory password update.";
            lblError.Visible = true;
            e.Cancel = true;
            return;
        }

        if (wantsPasswordChange)
        {
            if (txtConfirmNewPassword != null && txtNewPassword.Text != txtConfirmNewPassword.Text)
            {
                lblError.Text = "New password and confirmation do not match.";
                lblError.Visible = true;
                e.Cancel = true;
                return;
            }

            IslandEscapeMembershipProvider provider = Membership.Provider as IslandEscapeMembershipProvider;
            string pwdError = null;
            if (provider == null || !provider.ChangePasswordWithVerification(
                    userId,
                    txtCurrentPassword != null ? txtCurrentPassword.Text : string.Empty,
                    txtNewPassword.Text,
                    out pwdError))
            {
                lblError.Text = HttpUtility.HtmlEncode(pwdError ?? "Password could not be updated.");
                lblError.Visible = true;
                e.Cancel = true;
                return;
            }
        }

        // Save profile details
        string sql = "UPDATE Users SET FullName = @FullName, Phone = @Phone, Address = @Address WHERE UserID = @ID";
        List<SqlParameter> parameters = new List<SqlParameter>
        {
            DBHelper.ParamString("@FullName", updatedFullName, 100),
            DBHelper.ParamString("@Phone",    txtPhone.Text.Trim(), 20),
            DBHelper.ParamString("@Address",  txtAddress.Text.Trim(), 250),
            DBHelper.ParamInt("@ID",          userId)
        };
        DBHelper.ExecuteNonQuery(sql, parameters);

        if (wantsPasswordChange)
        {
            // Issue a fresh session token & cookie for this browser after revoking old sessions (V06)
            Helpers.IssueAuthenticatedSession(userId, email, updatedFullName, role, false, false, false);
            pnlForceChangeWarning.Visible = false;

            if (mustChange && role == "Admin")
            {
                Session["FlashMsg"] = "Password updated successfully. Welcome to the Admin Portal.";
                Session["FlashCss"] = "alert-success";
                Response.Redirect("~/Admin/Default.aspx");
                return;
            }
        }
        else
        {
            Session["UserName"] = updatedFullName;
            AuditLogger.Log("PROFILE_UPDATED", "Success", "User updated profile contact details.", userId, email);
        }

        fvProfile.ChangeMode(FormViewMode.ReadOnly);
        LoadProfile();

        lblSuccess.Text = wantsPasswordChange
            ? "Profile and password updated successfully."
            : "Profile updated successfully.";
        lblSuccess.CssClass = "alert alert-success d-block";
        lblSuccess.Visible = true;
    }
}
