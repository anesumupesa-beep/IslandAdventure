using System;
using System.Configuration;
using System.IO;
using System.Net.Mail;
using System.Web.Security;

public partial class Register : System.Web.UI.Page
{
    protected void Page_Load(object sender, EventArgs e)
    {
        if (Helpers.IsLoggedIn())
            Response.Redirect("~/Default.aspx");
    }

    protected void btnRegister_Click(object sender, EventArgs e)
    {
        if (!Page.IsValid) return;

        string email = txtEmail.Text.Trim().ToLowerInvariant();
        string policyError;
        if (!Helpers.ValidatePasswordPolicy(txtPassword.Text, out policyError))
        {
            lblError.Text = policyError;
            lblError.Visible = true;
            return;
        }

        IslandEscapeMembershipProvider provider = Membership.Provider as IslandEscapeMembershipProvider;
        if (provider == null)
        {
            lblError.Text = "Membership provider is not configured correctly.";
            lblError.Visible = true;
            return;
        }

        MembershipCreateStatus status = provider.CreateIslandEscapeUser(
            txtFullName.Text.Trim(),
            email,
            txtPassword.Text,
            txtPhone.Text.Trim(),
            txtAddress.Text.Trim());

        if (status == MembershipCreateStatus.Success)
        {
            AuditLogger.Log("REGISTER_SUCCESS", "Success", "New customer account registered.", null, email);
            SendRegistrationNotice(email, false);
            ShowGenericRegistrationConfirmation();
            return;
        }

        if (status == MembershipCreateStatus.DuplicateEmail || status == MembershipCreateStatus.DuplicateUserName)
        {
            // Return the exact same HTTP 200 UI response so attackers cannot enumerate registered emails (V11)
            AuditLogger.Log("REGISTER_DUPLICATE_ATTEMPT", "Ignored", "Registration attempted for an already-registered email.", null, email);
            SendRegistrationNotice(email, true);
            ShowGenericRegistrationConfirmation();
            return;
        }

        AuditLogger.Log("REGISTER_FAILURE", "Failure", "Registration failed with status: " + status.ToString(), null, email);
        lblError.Text = GetCreateUserError(status);
        lblError.Visible = true;
    }

    private void ShowGenericRegistrationConfirmation()
    {
        pnlForm.Visible = false;
        pnlRegistered.Visible = true;
    }

    private void SendRegistrationNotice(string recipientEmail, bool alreadyExists)
    {
        try
        {
            string fromAddress = ConfigurationManager.AppSettings["MailFrom"] ?? "no-reply@islandescape.mu";
            string smtpHost = ConfigurationManager.AppSettings["SmtpHost"];

            using (MailMessage mail = new MailMessage(fromAddress, recipientEmail))
            {
                mail.Subject = "Island Escape Adventures - Account Registration Notice";
                mail.IsBodyHtml = false;
                mail.Body = alreadyExists
                    ? "Hello,\r\n\r\nA registration attempt was made using your email address on Island Escape Adventures.\r\nIf you already have an account, you can sign in or request a password reset link.\r\n"
                    : "Hello,\r\n\r\nWelcome to Island Escape Adventures! Your customer account has been created and you may now sign in.\r\n";

                using (SmtpClient smtp = new SmtpClient())
                {
                    if (!string.IsNullOrWhiteSpace(smtpHost))
                    {
                        smtp.Host = smtpHost;
                    }
                    else
                    {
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
        catch (Exception ex)
        {
            AuditLogger.Log("MAIL_DELIVERY_WARNING", "Error", "Registration notice email delivery failed: " + ex.Message, null, recipientEmail);
        }
    }

    private string GetCreateUserError(MembershipCreateStatus status)
    {
        switch (status)
        {
            case MembershipCreateStatus.InvalidPassword:
                return Helpers.PasswordPolicyMessage;
            case MembershipCreateStatus.InvalidEmail:
                return "Please enter a valid email address.";
            default:
                return "Account creation failed. Please check your details and try again.";
        }
    }
}
