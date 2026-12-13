using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Web;
using System.Web.UI.WebControls;

public partial class PackageDetail : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (!IsPostBack)
            LoadPackage();
    }

    private void LoadPackage()
    {
        int packageId;
        if (!int.TryParse(Request.QueryString["id"], out packageId) || packageId <= 0)
        {
            pnlNotFound.Visible = true;
            fvPackage.Visible = false;
            return;
        }

        string sql = "SELECT PackageID, Name, Description, Price, Category, ImageURL FROM Packages WHERE PackageID = @ID AND IsAvailable = 1";
        List<SqlParameter> parameters = new List<SqlParameter> { DBHelper.ParamInt("@ID", packageId) };
        DataTable dt = DBHelper.ExecuteQuery(sql, parameters);

        if (dt.Rows.Count == 0)
        {
            pnlNotFound.Visible = true;
            fvPackage.Visible = false;
            return;
        }

        fvPackage.DataSource = dt;
        fvPackage.DataBind();
    }

    protected void btnAddToCart_Click(object sender, EventArgs e)
    {
        Helpers.RequireLogin(this);

        int packageId;
        if (!int.TryParse(Request.QueryString["id"], out packageId) || packageId <= 0)
            return;

        Label lblCartMsg = (Label)fvPackage.FindControl("lblCartMsg");
        HyperLink lnkViewCart = (HyperLink)fvPackage.FindControl("lnkViewCart");

        // Re-verify on the server that the package exists and is still marked IsAvailable = 1 (V05)
        int availableCount = Convert.ToInt32(DBHelper.ExecuteScalar(
            "SELECT COUNT(*) FROM Packages WHERE PackageID = @ID AND IsAvailable = 1",
            new List<SqlParameter> { DBHelper.ParamInt("@ID", packageId) }));

        if (availableCount == 0)
        {
            pnlNotFound.Visible = true;
            fvPackage.Visible = false;
            return;
        }

        TextBox txtQty = (TextBox)fvPackage.FindControl("txtQty");
        int qty;
        if (txtQty == null || !int.TryParse(txtQty.Text, out qty))
        {
            ShowCartFeedback(lblCartMsg, lnkViewCart, "Please enter a valid whole-number quantity between 1 and " + Helpers.MaxQuantityPerItem + ".", false);
            return;
        }

        string cartError;
        if (!Helpers.TryAddToCart(packageId, qty, out cartError))
        {
            ShowCartFeedback(lblCartMsg, lnkViewCart, cartError, false);
            return;
        }

        ShowCartFeedback(lblCartMsg, lnkViewCart, "Package added to your cart.", true);
    }

    private static void ShowCartFeedback(Label lblCartMsg, HyperLink lnkViewCart, string message, bool success)
    {
        if (lblCartMsg != null)
        {
            lblCartMsg.Text = HttpUtility.HtmlEncode(message);
            lblCartMsg.CssClass = success
                ? "alert alert-success d-block mt-3"
                : "alert alert-danger d-block mt-3";
            lblCartMsg.Visible = true;
        }

        if (lnkViewCart != null)
        {
            lnkViewCart.Visible = success;
        }
    }
}
