using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Settings;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public sealed class WonderkidDraftTests
{
    [Fact]
    public void DraftSaveAndUndoRestoreOriginalRawValues()
    {
        var world = new TestWorld();
        var journal = new ChangeJournal();
        var memory = new RecordedMemory(world.Memory, journal);
        var repo = new PlayerRepository(memory, world.Profile, TestWorld.ModuleBase);
        var writer = new PlayerWriter(memory, world.Profile, TestWorld.ModuleBase);
        var original = repo.Reload(TestWorld.Mainoo)!;
        var draft = new PlayerDraft(original);
        draft.Stage(PlayerFields.All.Single(f => f.Id == "Height"), 185);
        var (raw, positions) = draft.PreviewRatings();
        var plan = Wonderkid.Create(raw, positions, original.CurrentAbility, original.PotentialAbility, PlayerPosition.Striker, 180, 190);
        draft.StageWonderkid(plan);
        Assert.Equal(plan.Rca, draft.RecommendedAbility());
        Assert.Empty(journal.Groups);
        Assert.NotEmpty(plan.Changes);
        var saved = draft.Save(new EditService(writer, repo, journal: journal));
        Assert.Equal(plan.Rca, RcaCalculator.Calculate(saved));
        Assert.Equal(plan.Ability, saved.CurrentAbility);
        Assert.Equal(190, saved.PotentialAbility);
        Assert.Equal(185, saved.Height);
        Assert.Equal(original.DateOfBirth, saved.DateOfBirth);
        var group = Assert.Single(journal.Groups);
        Assert.Equal("Make a Wonderkid", group.Title);
        Assert.Empty(journal.Undo(group, world.Memory).Errors);
        var restored = repo.Reload(original.Address)!;
        Assert.Equal(original.RawAttributes, restored.RawAttributes);
        Assert.Equal(original.CurrentAbility, restored.CurrentAbility);
        Assert.Equal(original.PotentialAbility, restored.PotentialAbility);
        Assert.Equal(original.Height, restored.Height);
    }

    [Theory]
    [InlineData(AppLanguage.English)]
    [InlineData(AppLanguage.Vietnamese)]
    public void DialogRecalculatesWithoutTouchingInput(AppLanguage language)
    {
        AvaloniaTestThread.Run(() =>
        {
            var raw = Enumerable.Repeat((byte)50, Enum.GetValues<PlayerAttribute>().Length).ToArray();
            var positions = new byte[14];
            positions[11] = 20;
            positions[9] = 17;
            var oldLanguage = LanguageSetting.Current;
            var oldPath = LanguageSetting.SettingPathOverride;
            var temp = Path.GetTempFileName();
            LanguageSetting.SettingPathOverride = temp;
            LanguageSetting.Set(language);
            var window = new WonderkidDialog("Test", raw, positions, 100, 140) { ShowInTaskbar = false, Opacity = 0 };
            try
            {
                var content = (Control)window.Content!;
                window.Content = null;
                var surface = new Border { Background = UiKit.WindowBg, Child = content };
                window.Content = surface;
                window.Show();
                AvaloniaTestThread.RunJobs();
                Assert.Equal(155, window.Preview!.Rca);
                var controls = window.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
                controls[0].Value = 181;
                Assert.Equal(181, window.Preview.Rca);
                Assert.Equal(185, window.Preview.Potential);
                Assert.All(raw, x => Assert.Equal(50, x));
                Assert.True(window.GetVisualDescendants().OfType<DataGrid>().Single().Bounds.Height > 180);
                if (Environment.GetEnvironmentVariable("FM27_WONDERKID_RENDER") is { } path)
                {
                    using var image = new RenderTargetBitmap(new PixelSize(740, 556), new Vector(96,96));
                    AvaloniaTestThread.RunJobs();
                    image.Render(surface);
                    image.Save(Path.ChangeExtension(path, language + ".png"));
                }
            }
            finally
            {
                window.Close();
                LanguageSetting.Set(oldLanguage);
                LanguageSetting.SettingPathOverride = oldPath;
                File.Delete(temp);
            }
        });
    }

    sealed class RecordedMemory(IProcessMemory memory, ChangeJournal journal) : IProcessMemory
    {
        public bool TryRead(ulong address, Span<byte> buffer) => memory.TryRead(address, buffer);
        public bool TryWrite(ulong address, ReadOnlySpan<byte> data)
        {
            var before = memory.Read(address, data.Length);
            if (!memory.TryWrite(address, data)) return false;
            journal.Record(address, before, data.ToArray());
            return true;
        }
    }
}
