using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Web.Security;

public partial class Admin_ManageUsers : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (!IsPostBack)
            LoadUsers();
    }

    private void LoadUsers()
    {
        string sql = @"SELECT UserID, FullName, Email, Phone, DateRegistered, IsActive,
                              CASE WHEN LockoutEndUtc IS NOT NULL AND LockoutEndUtc > GETUTCDATE() THEN CAST(1 AS BIT) ELSE CAST(0 AS BIT) END AS IsLocked
                       FROM Users
                       WHERE Role = 'Customer'
                       ORDER BY DateRegistered DESC";
        gvUsers.DataSource = DBHelper.ExecuteQuery(sql);
        gvUsers.DataBind();
    }

    protected void gvUsers_RowCommand(object sender, System.Web.UI.WebControls.GridViewCommandEventArgs e)
    {
        if (e.CommandName == "Unlock")
        {
            string targetEmail = Convert.ToString(e.CommandArgument);
            if (Membership.Provider.UnlockUser(targetEmail))
            {
                Admin_AdminMaster.SetFlash("Account unlocked successfully.");
            }
            LoadUsers();
            return;
        }

        if (e.CommandName != "Activate" && e.CommandName != "Deactivate")
            return;

        int userId = Convert.ToInt32(e.CommandArgument);
        bool setActive = (e.CommandName == "Activate");

        // Revoke ActiveSessionToken immediately upon deactivation so open tickets cannot continue accessing the site (V06)
        string sql = @"UPDATE Users
                       SET IsActive = @Active,
                           ActiveSessionToken = CASE WHEN @Active = 0 THEN NULL ELSE ActiveSessionToken END
                       WHERE UserID = @ID AND Role = 'Customer'";
        List<SqlParameter> parms = new List<SqlParameter>
        {
            DBHelper.ParamBit("@Active", setActive),
            DBHelper.ParamInt("@ID", userId)
        };
        DBHelper.ExecuteNonQuery(sql, parms);

        AuditLogger.Log(
            setActive ? "ADMIN_USER_ACTIVATED" : "ADMIN_USER_DEACTIVATED",
            "Success",
            "Admin " + (setActive ? "activated" : "deactivated") + " customer UserID=" + userId + ".");

        Admin_AdminMaster.SetFlash("Account " + (setActive ? "activated." : "deactivated."),
            setActive ? "alert-success" : "alert-warning");

        LoadUsers();
    }

    protected void gvUsers_PageIndexChanging(object sender, System.Web.UI.WebControls.GridViewPageEventArgs e)
    {
        gvUsers.PageIndex = e.NewPageIndex;
        LoadUsers();
    }
}
