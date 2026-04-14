using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZKTecoWebBridge
{
    public partial class Form1 : Form
    {
        private BiotraCore _core;
        private Button btnInit;
        private TextBox txtLog;

        public Form1()
        {
            InitializeComponent();

            this.Text = "ZKTeco Web Bridge (Biométrico)";
            this.Size = new Size(600, 400);

            btnInit = new Button();
            btnInit.Text = "Iniciar Lector";
            btnInit.Location = new Point(20, 20);
            btnInit.Size = new Size(150, 40);
            btnInit.Click += new EventHandler(btnInit_Click);
            this.Controls.Add(btnInit);

            txtLog = new TextBox();
            txtLog.Multiline = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.Location = new Point(20, 80);
            txtLog.Size = new Size(540, 260);
            txtLog.ReadOnly = true;
            this.Controls.Add(txtLog);

            this.FormClosed += new FormClosedEventHandler(Form1_FormClosed);

            _core = new BiotraCore();
            _core.OnLog += msg => UpdateUI(msg);
            _core.Start();
        }

        private void btnInit_Click(object sender, EventArgs e)
        {
            _core.InitDevice();
        }

        private void UpdateUI(string text)
        {
            string msg = text + "\r\n";
            if (this.IsHandleCreated && !this.IsDisposed)
            {
                this.Invoke((MethodInvoker)delegate {
                    if (txtLog != null && !txtLog.IsDisposed)
                        txtLog.AppendText(msg);
                });
            }
        }

        private void Form1_FormClosed(object sender, FormClosedEventArgs e)
        {
            _core.Stop();
        }
    }
}
