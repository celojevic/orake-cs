namespace Orake.Client.DevSuite.Forms;

/// <summary>VB6 <c>frmEditor_News</c> (<c>HandleNewsEditor</c> fills it with the news the client has).</summary>
public sealed partial class NewsEditorForm : VbForm, IEditorForm
{
    public NewsEditorForm(DevSuiteHost host)
        : base(host, FormCaption, FormWidth, FormHeight)
    {
        InitializeComponent();
        _cmdCancel.Click += Hide;
        _cmdSave.Click += () =>
        {
            Client.Editors.SendEditNews(_txtNews.Text);
            Hide();
        };
    }

    public void Open()
    {
        _txtNews.Text = Vb.Trim(State.Session.News);
        Show();
    }
}
