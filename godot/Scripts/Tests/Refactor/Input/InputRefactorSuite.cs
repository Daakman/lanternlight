using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>Headless Stage 4 Input suite. Exit 0 when every pin holds.</summary>
public partial class InputRefactorSuite : Node
{
    public override async void _Ready()
    {
        var log = new InputSuiteLog();
        try
        {
            await InputCameraTests.RunAll(this, log);
            await InputPickZoomPanTests.RunAll(this, log);
            await InputHudClickThroughTests.RunAll(this, log);
            await InputModalFocusTests.RunAll(this, log);
        }
        catch (Exception ex)
        {
            log.Fail("suite", ex.Message);
        }

        GD.Print(log.Summary());
        GetTree().Quit(log.Failures == 0 ? 0 : 1);
    }
}

sealed class InputSuiteLog
{
    public int Passed { get; private set; }
    public int Failures { get; private set; }
    readonly List<string> _lines = [];

    public async Task Run(string name, Func<Task> body)
    {
        try
        {
            await body();
            Passed++;
            var line = "PASS " + name;
            _lines.Add(line);
            GD.Print(line);
        }
        catch (Exception ex)
        {
            Fail(name, ex.Message);
        }
    }

    public void Fail(string name, string message)
    {
        Failures++;
        var line = "FAIL " + name + ": " + message;
        _lines.Add(line);
        GD.Print(line);
    }

    public string Summary()
    {
        var total = Passed + Failures;
        return Failures == 0
            ? $"ALL {total} INPUT TESTS PASSED"
            : $"{Failures}/{total} INPUT TESTS FAILED";
    }
}
