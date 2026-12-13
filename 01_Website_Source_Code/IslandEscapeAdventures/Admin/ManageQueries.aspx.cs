using System;
using System.Collections.Generic;
using System.Data.SqlClient;

public partial class Admin_ManageQueries : System.Web.UI.Page
{
    // -1 = all, 0 = unresolved, 1 = resolved
    private int _filter = 0;

    protected void Page_Load(object sender, EventArgs e)
    {
        if (ViewState["Filter"] != null)
            _filter = (int)ViewState["Filter"];

        if (!IsPostBack)
            LoadQueries();
    }

    private void LoadQueries()
    {
        string sql = "SELECT QueryID, Name, Email, Subject, Message, DateSubmitted, IsResolved FROM ContactQueries";
        List<SqlParameter> parameters = new List<SqlParameter>();

        // Parameterized filter instead of string concatenation (V15)
        if (_filter == 0 || _filter == 1)
        {
            sql += " WHERE IsResolved = @IsResolved";
            parameters.Add(DBHelper.ParamBit("@IsResolved", _filter == 1));
        }

        sql += " ORDER BY DateSubmitted DESC";

        gvQueries.DataSource = DBHelper.ExecuteQuery(sql, parameters);
        gvQueries.DataBind();
    }

    protected void FilterBtn_Click(object sender, EventArgs e)
    {
        System.Web.UI.WebControls.LinkButton btn = (System.Web.UI.WebControls.LinkButton)sender;
        int parsedFilter;
        if (!int.TryParse(btn.CommandArgument, out parsedFilter) || parsedFilter < -1 || parsedFilter > 1)
        {
            parsedFilter = 0;
        }
        _filter = parsedFilter;
        ViewState["Filter"] = _filter;
        gvQueries.PageIndex = 0;
        LoadQueries();
    }

    protected void gvQueries_RowCommand(object sender, System.Web.UI.WebControls.GridViewCommandEventArgs e)
    {
        int queryId;
        if (!int.TryParse(Convert.ToString(e.CommandArgument), out queryId))
            return;

        bool resolve = (e.CommandName == "Resolve");

        string sql = "UPDATE ContactQueries SET IsResolved = @Val WHERE QueryID = @ID";
        List<SqlParameter> parms = new List<SqlParameter>
        {
            DBHelper.ParamBit("@Val", resolve),
            DBHelper.ParamInt("@ID", queryId)
        };
        DBHelper.ExecuteNonQuery(sql, parms);

        AuditLogger.Log(
            "ADMIN_QUERY_UPDATED",
            "Success",
            "Marked contact query ID=" + queryId + " as " + (resolve ? "Resolved" : "Open") + ".");

        LoadQueries();
    }

    protected void gvQueries_PageIndexChanging(object sender, System.Web.UI.WebControls.GridViewPageEventArgs e)
    {
        gvQueries.PageIndex = e.NewPageIndex;
        LoadQueries();
    }
}
