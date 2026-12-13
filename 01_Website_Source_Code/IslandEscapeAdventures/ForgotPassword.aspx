<%@ Page Title="Forgot Password" Language="C#" MasterPageFile="~/Site.master" AutoEventWireup="true" CodeFile="ForgotPassword.aspx.cs" Inherits="ForgotPassword" %>

<asp:Content ID="cMain" ContentPlaceHolderID="MainContent" runat="server">
<div class="container">
    <div class="auth-card card p-4">
        <h3 class="text-center mb-1 fw-bold">Reset Password</h3>

        <!-- Step 1: Enter email -->
        <asp:Panel ID="pnlRequestForm" runat="server">
            <p class="text-center text-muted mb-4">Enter your email to receive a one-time password reset link.</p>
            <asp:Label ID="lblRequestError" runat="server" CssClass="alert alert-danger d-block" Visible="false" />

            <div class="mb-3">
                <label class="form-label">Email Address</label>
                <asp:TextBox ID="txtEmail" runat="server" CssClass="form-control" TextMode="Email" placeholder="you@example.com" />
                <asp:RequiredFieldValidator runat="server" ControlToValidate="txtEmail" ValidationGroup="RequestReset"
                    ErrorMessage="Email is required." CssClass="text-danger small" Display="Dynamic" ForeColor="" />
            </div>

            <asp:Button ID="btnSendLink" runat="server" Text="Send Reset Link" ValidationGroup="RequestReset"
                CssClass="btn btn-warning w-100" OnClick="btnSendLink_Click" />
        </asp:Panel>

        <!-- Mode A2: Generic confirmation (no password on screen, no account enumeration) -->
        <asp:Panel ID="pnlRequestSent" runat="server" Visible="false">
            <div class="alert alert-info text-center mt-3">
                <h4 class="fw-bold h5">Check Your Email</h4>
                <p class="mb-0">If an active account exists for that email address, a one-time password reset link (valid for 15 minutes) has been sent.</p>
            </div>
        </asp:Panel>

        <!-- Mode B1: Set a new password using valid ?token= -->
        <asp:Panel ID="pnlSetNewPassword" runat="server" Visible="false">
            <p class="text-center text-muted mb-4">Enter and confirm your new password below.</p>
            <asp:Label ID="lblResetError" runat="server" CssClass="alert alert-danger d-block" Visible="false" />

            <div class="mb-3">
                <label class="form-label">New Password</label>
                <asp:TextBox ID="txtNewPassword" runat="server" CssClass="form-control" TextMode="Password" autocomplete="new-password" MaxLength="100" />
                <small class="text-muted">Min 8 characters with uppercase, lowercase, number, and special character.</small>
                <asp:RequiredFieldValidator runat="server" ControlToValidate="txtNewPassword" ValidationGroup="CompleteReset"
                    ErrorMessage="New password is required." CssClass="text-danger small" Display="Dynamic" ForeColor="" />
                <asp:RegularExpressionValidator runat="server" ControlToValidate="txtNewPassword" ValidationGroup="CompleteReset"
                    ValidationExpression="^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9]).{8,100}$"
                    ErrorMessage="Password must be 8+ characters with uppercase, lowercase, number, and symbol."
                    CssClass="text-danger small" Display="Dynamic" ForeColor="" />
            </div>

            <div class="mb-3">
                <label class="form-label">Confirm New Password</label>
                <asp:TextBox ID="txtConfirmPassword" runat="server" CssClass="form-control" TextMode="Password" autocomplete="new-password" />
                <asp:RequiredFieldValidator runat="server" ControlToValidate="txtConfirmPassword" ValidationGroup="CompleteReset"
                    ErrorMessage="Please confirm your new password." CssClass="text-danger small" Display="Dynamic" ForeColor="" />
                <asp:CompareValidator runat="server" ControlToValidate="txtConfirmPassword" ControlToCompare="txtNewPassword"
                    ValidationGroup="CompleteReset" ErrorMessage="Passwords do not match." CssClass="text-danger small" Display="Dynamic" ForeColor="" />
            </div>

            <asp:Button ID="btnCompleteReset" runat="server" Text="Update Password" ValidationGroup="CompleteReset"
                CssClass="btn btn-primary w-100" OnClick="btnCompleteReset_Click" />
        </asp:Panel>

        <!-- Mode B2: Invalid or expired token -->
        <asp:Panel ID="pnlInvalidToken" runat="server" Visible="false">
            <div class="alert alert-danger text-center mt-3">
                <h4 class="fw-bold h5">Invalid or Expired Link</h4>
                <p class="mb-0">This password reset link is invalid, has expired, or has already been used.</p>
            </div>
            <a href="~/ForgotPassword.aspx" runat="server" class="btn btn-outline-secondary w-100">Request a New Link</a>
        </asp:Panel>

        <!-- Mode B3: Password successfully updated -->
        <asp:Panel ID="pnlResetComplete" runat="server" Visible="false">
            <div class="alert alert-success text-center mt-3">
                <h4 class="fw-bold h5">Password Updated</h4>
                <p class="mb-0">Your password has been changed successfully. You may now sign in.</p>
            </div>
            <a href="~/Login.aspx" runat="server" class="btn btn-primary w-100">Go to Login</a>
        </asp:Panel>

        <p class="text-center mt-3 small">
            <a href="~/Login.aspx" runat="server">Back to Login</a>
        </p>
    </div>
</div>
</asp:Content>
