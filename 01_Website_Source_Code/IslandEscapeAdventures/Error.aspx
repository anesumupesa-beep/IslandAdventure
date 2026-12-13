<%@ Page Title="Error" Language="C#" MasterPageFile="~/Site.master" AutoEventWireup="true" CodeFile="Error.aspx.cs" Inherits="ErrorPage" %>

<asp:Content ID="cMain" ContentPlaceHolderID="MainContent" runat="server">
<div class="container py-5 text-center" style="max-width:600px;">
    <div class="card border-0 shadow-sm p-5">
        <div class="display-6 fw-bold text-danger mb-3">Something Went Wrong</div>
        <p class="text-muted mb-4">
            We encountered an unexpected issue while processing your request. No technical details are displayed for your security, and our team has logged the event.
        </p>
        <div>
            <a href="~/Default.aspx" runat="server" class="btn btn-primary px-4">Return to Home</a>
        </div>
    </div>
</div>
</asp:Content>
