namespace JasbyteArchive.Launcher;

internal static class McpConsent
{
    internal static Task<bool> ReviewAsync(string request, string result, CancellationToken token)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var dialog = new Form
                {
                    Text = "Jasbyte Archive · MCP 조회 확인", StartPosition = FormStartPosition.CenterScreen,
                    ClientSize = new Size(720, 560), MinimumSize = new Size(520, 440),
                    Padding = new Padding(16), TopMost = true, AutoScaleMode = AutoScaleMode.Dpi
                };
                var warning = new Label { Dock = DockStyle.Top, Height = 68,
                    Text = "직접 요청한 조회인지 확인하세요. 질문과 아래 결과를 AI가 외부로 보낼 수 있습니다. " +
                        "민감한 정보가 있으면 거절하세요. 보낸 내용은 회수할 수 없습니다.\n요청 도구와 입력" };
                var input = new TextBox { Dock = DockStyle.Top, Height = 85, Multiline = true,
                    ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = request.ReplaceLineEndings() };
                var preview = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    MaxLength = 0, ScrollBars = ScrollBars.Vertical, Text = result.ReplaceLineEndings() };
                if (preview.Text != result.ReplaceLineEndings()) throw new InvalidDataException();
                var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48,
                    FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 6, 0, 0) };
                var reject = new Button { Text = "거절", AutoSize = true, DialogResult = DialogResult.Cancel };
                var allow = new Button { Text = "이번 한 번 허용", AutoSize = true, DialogResult = DialogResult.OK };
                actions.Controls.AddRange([reject, allow]);
                dialog.Controls.AddRange([preview, new Label { Dock = DockStyle.Top, Height = 30,
                    Text = "전달할 결과", TextAlign = ContentAlignment.MiddleLeft }, input, warning, actions]);
                dialog.CancelButton = reject;
                dialog.Shown += (_, _) => reject.Focus();
                using var timer = new System.Windows.Forms.Timer { Interval = 200 };
                timer.Tick += (_, _) => { if (token.IsCancellationRequested) dialog.Close(); };
                timer.Start();
                completion.TrySetResult(!token.IsCancellationRequested && dialog.ShowDialog() == DialogResult.OK &&
                    !token.IsCancellationRequested);
            }
            catch (Exception) { completion.TrySetResult(false); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
