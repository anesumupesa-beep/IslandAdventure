using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Web;
using System.Web.UI.WebControls;

public partial class Cart : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (!IsPostBack)
            LoadCart();
    }

    private void LoadCart()
    {
        Dictionary<int, int> cart = Helpers.GetCart();

        DataTable dt = new DataTable();
        dt.Columns.Add("PackageID", typeof(int));
        dt.Columns.Add("Name",      typeof(string));
        dt.Columns.Add("Category",  typeof(string));
        dt.Columns.Add("Price",     typeof(decimal));
        dt.Columns.Add("Quantity",  typeof(int));

        decimal total = 0m;
        List<int> stalePackageIds = new List<int>();

        foreach (KeyValuePair<int, int> item in cart)
        {
            int packageId = item.Key;
            int qty = item.Value;

            if (qty < 1 || qty > Helpers.MaxQuantityPerItem)
            {
                stalePackageIds.Add(packageId);
                continue;
            }

            // Filter strictly on IsAvailable = 1 so soft-deleted packages cannot stay in the cart (V05)
            string sql = "SELECT Name, Category, Price FROM Packages WHERE PackageID = @ID AND IsAvailable = 1";
            List<SqlParameter> parms = new List<SqlParameter> { DBHelper.ParamInt("@ID", packageId) };
            DataTable pkg = DBHelper.ExecuteQuery(sql, parms);

            if (pkg.Rows.Count > 0)
            {
                decimal price = Convert.ToDecimal(pkg.Rows[0]["Price"]);
                decimal lineTotal = checked(price * qty);
                total = checked(total + lineTotal);
                dt.Rows.Add(packageId, pkg.Rows[0]["Name"], pkg.Rows[0]["Category"], price, qty);
            }
            else
            {
                stalePackageIds.Add(packageId);
            }
        }

        if (stalePackageIds.Count > 0)
        {
            foreach (int staleId in stalePackageIds)
            {
                Helpers.RemoveFromCart(staleId);
            }
            lblCartAlert.Text = "One or more unavailable or invalid items were automatically removed from your cart.";
            lblCartAlert.CssClass = "alert alert-warning d-block";
            lblCartAlert.Visible = true;
        }

        if (dt.Rows.Count == 0)
        {
            pnlEmpty.Visible = true;
            pnlCart.Visible = false;
            return;
        }

        pnlEmpty.Visible = false;
        pnlCart.Visible = true;

        gvCart.DataSource = dt;
        gvCart.DataBind();
        lblTotal.Text = total.ToString("N2");
    }

    protected void gvCart_RowCommand(object sender, GridViewCommandEventArgs e)
    {
        lblCartAlert.Visible = false;

        if (e.CommandName == "Remove")
        {
            int packageId;
            if (int.TryParse(Convert.ToString(e.CommandArgument), out packageId))
            {
                Helpers.RemoveFromCart(packageId);
            }
        }
        else if (e.CommandName == "UpdateQty")
        {
            string[] parts = Convert.ToString(e.CommandArgument).Split(',');
            int packageId;
            if (parts.Length > 0 && int.TryParse(parts[0], out packageId))
            {
                GridViewRow row = (GridViewRow)((LinkButton)e.CommandSource).NamingContainer;
                TextBox txtQty = (TextBox)row.FindControl("txtQty");
                int qty;
                if (txtQty == null || !int.TryParse(txtQty.Text, out qty))
                {
                    lblCartAlert.Text = "Please enter a valid quantity between 1 and " + Helpers.MaxQuantityPerItem + " (or 0 to remove).";
                    lblCartAlert.CssClass = "alert alert-danger d-block";
                    lblCartAlert.Visible = true;
                }
                else
                {
                    string updateError;
                    if (!Helpers.TryUpdateCartQty(packageId, qty, out updateError))
                    {
                        lblCartAlert.Text = HttpUtility.HtmlEncode(updateError);
                        lblCartAlert.CssClass = "alert alert-danger d-block";
                        lblCartAlert.Visible = true;
                    }
                }
            }
        }

        LoadCart();
    }
}
