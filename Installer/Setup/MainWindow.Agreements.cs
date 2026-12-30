using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace RabbidLab.Setup;

// the license agreement and the risk notice, and the name of this installation
public partial class MainWindow
{
    // the installed copy has the same text, so it was accepted before
    private bool isLicenseAccepted;
    private bool isNoticeAccepted;

    private void FillAgreements()
    {
        var license = PackedText("LICENSE.txt");
        var paragraphs = license.Split(["\n\n"], StringSplitOptions.RemoveEmptyEntries).Select(OneParagraph);
        LicenseText.Text = string.Join("\n\n", paragraphs);
        isLicenseAccepted = IsUpdate && HasText(ProgramFolder.License(choices.InstallDir), license);

        var notice = PackedText("notice.txt");
        ShowNotice(notice);
        isNoticeAccepted = IsUpdate && HasText(ProgramFolder.Notice(choices.InstallDir), notice);
    }

    private static string PackedText(string name)
    {
        using var reader = new StreamReader(Payload.Open(name));
        return WithoutReturns(reader.ReadToEnd());
    }

    private static bool HasText(string file, string text)
    {
        try
        {
            return File.Exists(file) && WithoutReturns(File.ReadAllText(file)) == text;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string WithoutReturns(string text) => text.Replace("\r\n", "\n").Trim();

    // the file breaks its lines for a terminal
    private static string OneParagraph(string lines) => string.Join(" ", lines.Split('\n').Select(line => line.Trim()));

    // a title and a version, then paragraphs that each start with their heading
    private void ShowNotice(string notice)
    {
        var blocks = Regex.Split(notice, @"\n[ \t]*\n")
            .Select(block => block.Split('\n').Select(line => line.Trim()).ToArray())
            .ToList();
        NoticeTitle.Text = blocks[0][0];
        NoticeLead.Text = $"Notice version {blocks[0][1]}. Read the notice to the end, then accept it to continue.";

        for (var i = 1; i < blocks.Count; i++)
        {
            var heading = Text($"{i}. {blocks[i][0]}", 13);
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, 10, 0, 2);
            NoticeText.Children.Add(heading);

            var text = Text(string.Join(" ", blocks[i].Skip(1)), 12.5);
            text.LineHeight = 19;
            text.Opacity = 0.85;
            NoticeText.Children.Add(text);
        }
    }

    private bool IsAgreed(string key)
    {
        switch (key)
        {
            case "license":
                return AgreeBox.IsChecked == true;
            case "notice":
                return NoticeBox.IsChecked == true;
            default:
                return true;
        }
    }

    private void Agree_Changed(object sender, RoutedEventArgs e) => NextButton.IsEnabled = IsAgreed(pages[at].Key);

    // the box can be ticked once the notice was read to the end
    private void Notice_Scrolled(object sender, ScrollChangedEventArgs e)
    {
        var isAtEnd = NoticeScroll.ActualHeight > 0 && NoticeScroll.VerticalOffset >= NoticeScroll.ScrollableHeight - 2;
        if (isAtEnd && !NoticeBox.IsEnabled)
        {
            NoticeBox.IsEnabled = true;
            NoticeBox.Content = "I understand and accept the risk";
        }
    }

    private void FillName()
    {
        var suggested = ThisComputer.SuggestedName;
        InstallNameBox.Text = choices.InstallName.Length > 0 ? choices.InstallName : suggested;
        var isSuggested = suggested.Length > 0 && InstallNameBox.Text == suggested;
        InstallNameHint.Text = (isSuggested ? $"Taken from this computer's domain, {ThisComputer.Domain}. Change it if people know it by another name. " : "")
            + "Leave it blank to keep Rabbid Lab.";
        ShowWhere();
    }

    private void InstallName_Changed(object sender, TextChangedEventArgs e) => ShowWhere();

    // where the name shows, as it's typed
    private void ShowWhere()
    {
        var name = InstallNameBox.Text.Trim();
        var isNamed = name.Length > 0;
        WhereList.Children.Clear();
        AddWhere("Installed apps on people's computers", isNamed ? $"{name} Client" : "Rabbid Lab Client");
        AddWhere("Installed apps on this server", isNamed ? $"{name} Server ({Edition.Name})" : $"{Edition.Name} Server");
        AddWhere("The client's menu and window", isNamed ? name : "Rabbid Lab");
        AddWhere("The console", "Rabbid Lab");
        FitHeight();
    }

    private void AddWhere(string place, string name)
    {
        var text = Line(name, 13);
        text.FontWeight = FontWeights.SemiBold;
        WhereList.Children.Add(LabelledRow(text, place));
    }

    private string SaveName()
    {
        var problem = Choices.InstallNameProblem(InstallNameBox.Text);
        if (problem == null)
        {
            choices.InstallName = InstallNameBox.Text.Trim();
        }

        return problem;
    }
}
