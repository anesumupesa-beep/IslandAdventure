using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Web;

public partial class Checkout : System.Web.UI.Page
{
    private sealed class VerifiedOrderLine
    {
        public int PackageID;
        public int Quantity;
        public decimal UnitPrice;
    }

    protected void Page_Load(object sender, EventArgs e)
    {
        Helpers.RequireLogin(this);

        if (!IsPostBack)
            LoadSummary();
    }

    private void LoadSummary()
    {
        Dictionary<int, int> cart = Helpers.GetCart();

        decimal total;
        DataTable dt = BuildCartTable(cart, out total);

        if (dt.Rows.Count == 0)
        {
            pnlEmpty.Visible = true;
            pnlCheckout.Visible = false;
            return;
        }

        pnlEmpty.Visible = false;
        pnlCheckout.Visible = true;

        rptSummary.DataSource = dt;
        rptSummary.DataBind();
        lblTotal.Text = total.ToString("N2");
    }

    private DataTable BuildCartTable(Dictionary<int, int> cart, out decimal total)
    {
        DataTable dt = new DataTable();
        dt.Columns.Add("Name",     typeof(string));
        dt.Columns.Add("Price",    typeof(decimal));
        dt.Columns.Add("Quantity", typeof(int));

        total = 0m;
        List<int> staleIds = new List<int>();

        foreach (KeyValuePair<int, int> item in cart)
        {
            if (item.Value < 1 || item.Value > Helpers.MaxQuantityPerItem)
            {
                staleIds.Add(item.Key);
                continue;
            }

            // Filter strictly on IsAvailable = 1 (V05)
            string sql = "SELECT Name, Price FROM Packages WHERE PackageID = @ID AND IsAvailable = 1";
            List<SqlParameter> parms = new List<SqlParameter> { DBHelper.ParamInt("@ID", item.Key) };
            DataTable pkg = DBHelper.ExecuteQuery(sql, parms);
            if (pkg.Rows.Count > 0)
            {
                decimal price = Convert.ToDecimal(pkg.Rows[0]["Price"]);
                decimal lineTotal = checked(price * item.Value);
                total = checked(total + lineTotal);
                dt.Rows.Add(pkg.Rows[0]["Name"], price, item.Value);
            }
            else
            {
                staleIds.Add(item.Key);
            }
        }

        foreach (int staleId in staleIds)
        {
            Helpers.RemoveFromCart(staleId);
        }

        return dt;
    }

    protected void btnPay_Click(object sender, EventArgs e)
    {
        // Capture and immediately scrub sensitive card inputs from server controls so PAN/CVV never re-render (V13)
        string cardHolder = txtCardName.Text;
        string rawPan = txtCardNumber.Text;
        string rawExpiry = txtExpiry.Text;
        string rawCvv = txtCVV.Text;

        txtCardNumber.Text = string.Empty;
        txtCVV.Text = string.Empty;
        lblPayError.Visible = false;

        if (!Page.IsValid)
        {
            LoadSummary();
            return;
        }

        Dictionary<int, int> cart = Helpers.GetCart();
        if (cart.Count == 0)
        {
            LoadSummary();
            return;
        }

        int userId = Helpers.GetUserID();
        string userEmail = Helpers.GetUserEmail();

        // Execute availability verification, payment authorization, Order insert, and OrderItems inserts
        // inside a single atomic SQL transaction (V05 / V13)
        using (SqlConnection conn = DBHelper.GetConnection())
        using (SqlTransaction tx = conn.BeginTransaction())
        {
            try
            {
                List<VerifiedOrderLine> verifiedLines = new List<VerifiedOrderLine>();
                decimal verifiedTotal = 0m;

                foreach (KeyValuePair<int, int> item in cart)
                {
                    if (item.Value < 1 || item.Value > Helpers.MaxQuantityPerItem)
                    {
                        tx.Rollback();
                        AuditLogger.Log("CHECKOUT_VALIDATION_FAILED", "Blocked", "Invalid item quantity detected at checkout.", userId, userEmail);
                        ShowCheckoutError("Invalid quantity detected in your cart. Quantities must be between 1 and " + Helpers.MaxQuantityPerItem + ".");
                        return;
                    }

                    string pkgSql = "SELECT Price, IsAvailable FROM Packages WITH (UPDLOCK, HOLDLOCK) WHERE PackageID = @ID";
                    decimal unitPrice = 0m;
                    bool isAvailable = false;
                    bool found = false;

                    using (SqlCommand pkgCmd = new SqlCommand(pkgSql, conn, tx))
                    {
                        pkgCmd.Parameters.Add(DBHelper.ParamInt("@ID", item.Key));
                        using (SqlDataReader reader = pkgCmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                found = true;
                                unitPrice = Convert.ToDecimal(reader["Price"]);
                                isAvailable = Convert.ToBoolean(reader["IsAvailable"]);
                            }
                        }
                    }

                    if (!found || !isAvailable || unitPrice <= 0m)
                    {
                        tx.Rollback();
                        Helpers.RemoveFromCart(item.Key);
                        AuditLogger.Log("CHECKOUT_VALIDATION_FAILED", "Blocked", "Unavailable package ID=" + item.Key + " blocked at checkout.", userId, userEmail);
                        ShowCheckoutError("One or more packages in your cart are no longer available and have been removed. Please review your updated order.");
                        return;
                    }

                    decimal lineTotal = checked(unitPrice * item.Value);
                    verifiedTotal = checked(verifiedTotal + lineTotal);

                    verifiedLines.Add(new VerifiedOrderLine
                    {
                        PackageID = item.Key,
                        Quantity = item.Value,
                        UnitPrice = unitPrice
                    });
                }

                if (verifiedLines.Count == 0 || verifiedTotal <= 0m)
                {
                    tx.Rollback();
                    ShowCheckoutError("Your order total must be greater than zero.");
                    return;
                }

                // Authorize payment via server-side Luhn, expiry, CVV, and simulated gateway verification (V13)
                string lastFour;
                string authRef;
                string paymentFailure;
                if (!PaymentService.AuthorizeSimulatedPayment(
                        cardHolder,
                        rawPan,
                        rawExpiry,
                        rawCvv,
                        verifiedTotal,
                        out lastFour,
                        out authRef,
                        out paymentFailure))
                {
                    tx.Rollback();
                    AuditLogger.Log("CHECKOUT_PAYMENT_DECLINED", "Failure", "Simulated payment authorization failed: " + paymentFailure, userId, userEmail);
                    ShowCheckoutError(paymentFailure);
                    return;
                }

                // Discard raw card variables immediately after authorization
                rawPan = null;
                rawCvv = null;

                string orderSql = @"INSERT INTO Orders (UserID, OrderDate, TotalAmount, PaymentStatus, CardLastFour)
                                    OUTPUT INSERTED.OrderID
                                    VALUES (@UserID, GETDATE(), @Total, 'Paid', @LastFour)";

                int orderId;
                using (SqlCommand orderCmd = new SqlCommand(orderSql, conn, tx))
                {
                    orderCmd.Parameters.Add(DBHelper.ParamInt("@UserID", userId));
                    orderCmd.Parameters.Add(DBHelper.ParamDecimal("@Total", verifiedTotal));
                    orderCmd.Parameters.Add(DBHelper.ParamString("@LastFour", lastFour, 4));
                    orderId = Convert.ToInt32(orderCmd.ExecuteScalar());
                }

                string itemSql = @"INSERT INTO OrderItems (OrderID, PackageID, Quantity, UnitPrice)
                                   VALUES (@OrderID, @PackageID, @Qty, @Price)";

                foreach (VerifiedOrderLine line in verifiedLines)
                {
                    using (SqlCommand itemCmd = new SqlCommand(itemSql, conn, tx))
                    {
                        itemCmd.Parameters.Add(DBHelper.ParamInt("@OrderID", orderId));
                        itemCmd.Parameters.Add(DBHelper.ParamInt("@PackageID", line.PackageID));
                        itemCmd.Parameters.Add(DBHelper.ParamInt("@Qty", line.Quantity));
                        itemCmd.Parameters.Add(DBHelper.ParamDecimal("@Price", line.UnitPrice));
                        itemCmd.ExecuteNonQuery();
                    }
                }

                tx.Commit();

                AuditLogger.Log(
                    "ORDER_CREATED",
                    "Success",
                    "Order #" + orderId + " confirmed (Total=Rs " + verifiedTotal.ToString("N2") + ", AuthRef=" + authRef + ").",
                    userId,
                    userEmail);
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        Helpers.ClearCart();
        Response.Redirect("~/PurchaseHistory.aspx?new=1");
    }

    private void ShowCheckoutError(string message)
    {
        lblPayError.Text = HttpUtility.HtmlEncode(message);
        lblPayError.Visible = true;
        LoadSummary();
    }
}
