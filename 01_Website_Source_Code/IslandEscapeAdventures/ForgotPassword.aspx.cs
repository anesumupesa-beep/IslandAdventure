using System;
using System.Configuration;
using System.IO;
using System.Net.Mail;
using System.Web;
using System.Web.Security;

public partial class ForgotPassword : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (!IsPostBack)
        {
            string token = Request.QueryString["token"];
            if (!string.IsNullOrEmpty(token))
            {
                pnlRequestForm.Visible = false;

                IslandEscapeMembershipProvider provider = Membership.Provider as IslandEscapeMembershipProvider;
                if (provider != null && provider.ValidatePasswordResetToken(token))
                {
                    pnlSetNewPassword.Visible = true;
                }
                else
                {
                    pnlInvalidToken.Visible = true;
                }
            }
        }
    }



    protected void btnSendLink_Click(object sender, EventArgs e)
    {
        if (!Page.IsValid) return;

        string email = txtEmail.Text.Trim().ToLower();
        IslandEscapeMembershipProvider provider = Membership.Provider as IslandEscapeMembershipProvider;

        if (provider != null)
        {
            string rawToken = provider.CreatePasswordResetToken(email, Request.UserHostAddress);
            if (!string.IsNullOrEmpty(rawToken))
            {
                string relativePath = ResolveUrl("~/ForgotPassword.aspx") + "?token=" + HttpUtility.UrlEncode(rawToken);
                string resetUrl = Request.Url.GetLeftPart(UriPartial.Authority) + relativePath;
                SendPasswordResetEmail(email, resetUrl);
            }
        }

        // Always show the exact same response whether or not the email exists
        pnlRequestForm.Visible = false;
        pnlRequestSent.Visible = true;
    }

    protected void btnCompleteReset_Click(object sender, EventArgs e)
    {
        if (!Page.IsValid) return;

        string token = Request.QueryString["token"];
        string newPassword = txtNewPassword.Text;

        IslandEscapeMembershipProvider provider = Membership.Provider as IslandEscapeMembershipProvider;
        if (provider == null)
        {
            lblResetError.Text = "Authentication provider unavailable.";
            lblResetError.Visible = true;
            return;
        }

        string policyError;
        if (!Helpers.ValidatePasswordPolicy(newPassword, out policyError))
        {
            lblResetError.Text = policyError;
            lblResetError.Visible = true;
            return;
        }

        bool updated = provider.CompletePasswordReset(token, newPassword);
        pnlSetNewPassword.Visible = false;

        if (updated)
        {
            pnlResetComplete.Visible = true;
        }
        else
        {
            pnlInvalidToken.Visible = true;
        }
    }

    private void SendPasswordResetEmail(string recipientEmail, string resetUrl)
    {
        string fromAddress = ConfigurationManager.AppSettings["MailFrom"] ?? "no-reply@islandescape.mu";
        string smtpHost = ConfigurationManager.AppSettings["SmtpHost"];

        using (MailMessage mail = new MailMessage(fromAddress, recipientEmail))
        {
            mail.Subject = "Island Escape Adventures - Password Reset Request";
            mail.IsBodyHtml = false;
            mail.Body = "Hello,\r\n\r\n"
                      + "We received a request to reset your Island Escape Adventures password.\r\n"
                      + "Use the one-time link below within 15 minutes to set a new password:\r\n\r\n"
                      + resetUrl + "\r\n\r\n"
                      + "If you did not request this, you can safely ignore this email. Your password has not been changed.\r\n";

            using (SmtpClient smtp = new SmtpClient())
            {
                if (!string.IsNullOrWhiteSpace(smtpHost))
                {
                    smtp.Host = smtpHost;
                }
                else
                {
                    // Local development / lab fallback: write .eml into protected App_Data\MailDrop
                    string mailDropDir = Server.MapPath("~/App_Data/MailDrop");
                    if (!Directory.Exists(mailDropDir))
                    {
                        Directory.CreateDirectory(mailDropDir);
                    }
                    smtp.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
                    smtp.PickupDirectoryLocation = mailDropDir;
                }

                smtp.Send(mail);
            }
        }
    }
}