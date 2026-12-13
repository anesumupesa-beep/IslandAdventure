using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Text.RegularExpressions;

public partial class Admin_ManagePackages : System.Web.UI.Page
{
    private static readonly HashSet<string> AllowedCategories = new HashSet<string>(StringComparer.Ordinal)
    {
        "Hotels", "Dining", "Airport Transfer", "Excursions", "Sea Activities"
    };

    protected void Page_Load(object sender, EventArgs e)
    {
        if (!IsPostBack)
            LoadPackages();
    }

    private void LoadPackages()
    {
        string sql = "SELECT PackageID, Name, Category, Price, IsAvailable FROM Packages ORDER BY Category, Name";
        gvPackages.DataSource = DBHelper.ExecuteQuery(sql);
        gvPackages.DataBind();
    }

    protected void btnSave_Click(object sender, EventArgs e)
    {
        if (!Page.IsValid) return;

        int packageId;
        if (!int.TryParse(hdnPackageID.Value, out packageId) || packageId < 0)
        {
            Admin_AdminMaster.SetFlash("Invalid package identifier.", "alert-danger");
            return;
        }

        decimal price;
        if (!decimal.TryParse(txtPrice.Text, out price) || price <= 0m || price > 1000000m)
        {
            Admin_AdminMaster.SetFlash("Price must be a positive amount between Rs 0.01 and Rs 1,000,000.00.", "alert-danger");
            return;
        }

        string category = ddlCategory.SelectedValue;
        if (!AllowedCategories.Contains(category))
        {
            Admin_AdminMaster.SetFlash("Invalid package category selected.", "alert-danger");
            return;
        }

        // Reject attribute-breakout XSS or dangerous URI schemes in ImageURL on input as well as output (V07)
        string rawImg = txtImageURL.Text.Trim();
        string safeImg;
        if (string.IsNullOrEmpty(rawImg))
        {
            safeImg = "images/packages/default-package.jpg";
        }
        else if (Regex.IsMatch(rawImg, @"^[A-Za-z0-9_\-./]+$") && !rawImg.Contains(".."))
        {
            safeImg = rawImg.Contains("/") ? rawImg.TrimStart('/') : ("images/packages/" + rawImg);
        }
        else
        {
            Uri parsedUri;
            if (Uri.TryCreate(rawImg, UriKind.Absolute, out parsedUri) &&
                string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                rawImg.IndexOfAny(new char[] { '\'', '"', '<', '>', '`' }) < 0)
            {
                safeImg = parsedUri.AbsoluteUri;
            }
            else
            {
                AuditLogger.Log("ADMIN_INVALID_PACKAGE_INPUT", "Blocked", "Rejected unsafe package ImageURL input.");
                Admin_AdminMaster.SetFlash("Invalid image path. Enter a clean filename (e.g. hotel-lemorne.jpg), a relative path under images/, or an https:// URL.", "alert-danger");
                return;
            }
        }

        string cleanName = txtName.Text.Trim();
        if (packageId == 0)
        {
            string sql = @"INSERT INTO Packages (Name, Description, Price, Category, ImageURL, IsAvailable)
                           VALUES (@Name, @Desc, @Price, @Cat, @Img, @Avail)";
            DBHelper.ExecuteNonQuery(sql, BuildParams(cleanName, price, category, safeImg));
            AuditLogger.Log("ADMIN_PACKAGE_ADDED", "Success", "Added package '" + cleanName + "' (Rs " + price.ToString("N2") + ").");
            Admin_AdminMaster.SetFlash("Package added successfully.");
        }
        else
        {
            string sql = @"UPDATE Packages SET Name=@Name, Description=@Desc, Price=@Price,
                           Category=@Cat, ImageURL=@Img, IsAvailable=@Avail
                           WHERE PackageID=@ID";
            List<SqlParameter> parms = BuildParams(cleanName, price, category, safeImg);
            parms.Add(DBHelper.ParamInt("@ID", packageId));
            DBHelper.ExecuteNonQuery(sql, parms);
            AuditLogger.Log("ADMIN_PACKAGE_UPDATED", "Success", "Updated package ID=" + packageId + " ('" + cleanName + "', Rs " + price.ToString("N2") + ").");
            Admin_AdminMaster.SetFlash("Package updated successfully.");
        }

        ClearForm();
        LoadPackages();
    }

    private List<SqlParameter> BuildParams(string cleanName, decimal price, string category, string safeImg)
    {
        return new List<SqlParameter>
        {
            DBHelper.ParamString("@Name",  cleanName, 150),
            DBHelper.ParamString("@Desc",  txtDescription.Text.Trim(), 1000),
            DBHelper.ParamDecimal("@Price", price),
            DBHelper.ParamString("@Cat",   category, 50),
            DBHelper.ParamString("@Img",   safeImg, 300),
            DBHelper.ParamBit("@Avail",    chkAvailable.Checked)
        };
    }

    protected void gvPackages_RowCommand(object sender, System.Web.UI.WebControls.GridViewCommandEventArgs e)
    {
        int packageId;
        if (!int.TryParse(Convert.ToString(e.CommandArgument), out packageId))
            return;

        if (e.CommandName == "DeletePkg")
        {
            DBHelper.ExecuteNonQuery("UPDATE Packages SET IsAvailable = 0 WHERE PackageID = @ID",
                new List<SqlParameter> { DBHelper.ParamInt("@ID", packageId) });
            AuditLogger.Log("ADMIN_PACKAGE_REMOVED", "Success", "Soft-deleted package ID=" + packageId + " (IsAvailable=0).");
            Admin_AdminMaster.SetFlash("Package removed from the public catalogue.", "alert-warning");
        }
        else if (e.CommandName == "EditPkg")
        {
            string sql = "SELECT * FROM Packages WHERE PackageID = @ID";
            DataTable dt = DBHelper.ExecuteQuery(sql, new List<SqlParameter> { DBHelper.ParamInt("@ID", packageId) });
            if (dt.Rows.Count > 0)
            {
                DataRow row = dt.Rows[0];
                hdnPackageID.Value        = packageId.ToString();
                txtName.Text              = row["Name"].ToString();
                txtDescription.Text       = row["Description"].ToString();
                txtPrice.Text             = row["Price"].ToString();
                ddlCategory.SelectedValue = row["Category"].ToString();
                txtImageURL.Text          = row["ImageURL"].ToString();
                chkAvailable.Checked      = Convert.ToBoolean(row["IsAvailable"]);
                lblFormTitle.Text         = "Edit Package";
            }
        }

        LoadPackages();
    }

    protected void btnCancel_Click(object sender, EventArgs e)
    {
        ClearForm();
    }

    private void ClearForm()
    {
        hdnPackageID.Value   = "0";
        txtName.Text         = "";
        txtDescription.Text  = "";
        txtPrice.Text        = "";
        txtImageURL.Text     = "";
        chkAvailable.Checked = true;
        lblFormTitle.Text    = "Add New Package";
    }

    protected void gvPackages_PageIndexChanging(object sender, System.Web.UI.WebControls.GridViewPageEventArgs e)
    {
        gvPackages.PageIndex = e.NewPageIndex;
        LoadPackages();
    }
}
