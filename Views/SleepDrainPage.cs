using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Battery lost while the laptop slept, per sleep, with a verdict and the hibernate-after setting.</summary>
public static class SleepDrainPage
{
    private static SleepDrain.Info? _info;

    public static FindingsView Create() => new(
        Tr("Uykuda Pil Tüketimi"),
        Tr("Kapak kapalıyken ya da uyku modundayken pilin ne kadar hızlı azaldığı. Windows bunu pil raporunda tutar ama hiç göstermez. Uykuda pil hızlı bitiyorsa genelde bir sürücü ya da program bilgisayarı uyandırıyordur."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("3 saat uykudan sonra hazırda beklet"), Accent = true, NeedsSelection = false,
                Confirm = _ => Tr("Pildeyken 3 saat uyuduktan sonra bilgisayar hazırda bekletmeye geçsin mi?\n\nHazırda bekletmede pil neredeyse hiç harcanmaz; açılış birkaç saniye uzar. İşlem Geçmişi'nden geri alınabilir."),
                Run = _ =>
                {
                    if (_info is { HibernateOn: false }) return new FixResult(0, new() { Tr("Hazırda bekletme bu bilgisayarda kapalı. Güç ve Uyku sayfasından ya da “powercfg /h on” ile açılabilir.") });
                    var err = SleepDrain.SetHibernateAfter(3 * 3600);
                    return err == null ? new FixResult(1, new(), Tr("✓ Pildeyken 3 saat uykudan sonra hazırda bekletmeye geçecek.")) : new FixResult(0, new() { err });
                }
            },
            new FindingAction
            {
                Label = Tr("Ayrıntılı uyku raporu"), NeedsSelection = false,
                Run = _ =>
                {
                    var (path, error) = SleepDrain.SleepStudy();
                    if (path == null)
                        return new FixResult(0, new() { Tr("Ayrıntılı rapor yalnızca Modern Bekleme (S0) destekleyen bilgisayarlarda ve yönetici modunda oluşturulabilir.") + (string.IsNullOrEmpty(error) ? "" : "\n\n" + error) });
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return new FixResult(0, new(), Tr("Rapor tarayıcıda açıldı: uykudayken pili en çok kullanan bileşenler orada yazar."));
                }
            }
        },
        footer: Tr("Pil raporu yalnızca son birkaç günü tutar. Prize takılıyken geçen uykular ve 15 dakikadan kısa uykular hesaba katılmaz. Bilgisayarı neyin uyandırdığını Güç ve Uyku sayfasında görebilirsin."),
        whenHeader: "Başlangıç", reasonHeader: "Ne kadar pil gitti", kindHeader: "Süre", selectable: false, showLocation: false, needsAdminNote: false, stateHeader: "Değerlendirme")
    {
        Extra = BuildExtra,
        SummaryText = items =>
        {
            if (_info is not { HasBattery: true }) return Tr("Bu bilgisayarda pil yok.");
            if (_info.Sessions.Count == 0) return Tr("Son günlerde pilde geçen bir uyku kaydı yok.");
            return Trf("{0} uyku · ortalama saatte %{1:0.0} pil", _info.Sessions.Count, _info.AveragePerHour);
        }
    };

    private static (double ok, double high) Limits(bool modern) => modern ? (1.0, 2.0) : (0.5, 1.0);

    private static string Verdict(double perHour, bool modern)
    {
        var (ok, high) = Limits(modern);
        return perHour <= ok ? Tr("Normal") : perHour <= high ? Tr("Biraz yüksek") : Tr("Yüksek");
    }

    private static List<Finding> Scan(Action<string> progress)
    {
        progress(Tr("Pil raporu okunuyor…"));
        _info = SleepDrain.Load();
        return _info.Sessions.OrderByDescending(s => s.Start).Select(s => new Finding
        {
            Name = $"{s.Start:d MMM HH:mm} → {s.End:d MMM HH:mm}",
            KindText = Fmt.Duration(s.End - s.Start),
            Reason = Trf("%{0:0.0} pil gitti · saatte %{1:0.0}", s.PercentLost, s.PerHour),
            When = s.Start,
            State = Verdict(s.PerHour, _info.ModernStandby),
            Actionable = false
        }).ToList();
    }

    private static FrameworkElement? BuildExtra(List<Finding> items)
    {
        if (_info is not { HasBattery: true }) return null;
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("TextPrimary") };
        var mode = _info.ModernStandby
            ? Tr("Bu bilgisayar Modern Bekleme (S0) kullanıyor: uykudayken de ağa bağlı kalır, bu yüzden biraz pil harcaması normaldir (saatte %1'e kadar).")
            : Tr("Bu bilgisayar klasik uyku (S3) kullanıyor: uykuda pil neredeyse hiç azalmamalı (saatte %0,5'e kadar normal).");
        tb.Inlines.Add(new Run(mode));
        if (_info.Sessions.Count > 0)
        {
            var avg = _info.AveragePerHour;
            tb.Inlines.Add(new LineBreak());
            var days = avg > 0 ? 100 / avg / 24 : 0;
            var line = Trf("Ortalama saatte %{0:0.0}: dolu bir pil uykuda yaklaşık {1:0.#} gün dayanır.", avg, days);
            var (_, high) = Limits(_info.ModernStandby);
            tb.Inlines.Add(new Run(line) { FontWeight = FontWeights.SemiBold, Foreground = avg > high ? (Brush)Application.Current.FindResource("Warn") : tb.Foreground });
            if (avg > high)
            {
                tb.Inlines.Add(new LineBreak());
                tb.Inlines.Add(new Run(Tr("Bu yüksek. Uyandırma nedenlerine Güç ve Uyku sayfasından bak; uzun uykularda hazırda bekletmeye geçmek pili korur.")) { Foreground = (Brush)Application.Current.FindResource("TextSecondary") });
            }
        }
        tb.Inlines.Add(new LineBreak());
        var hib = !_info.HibernateOn ? Tr("Hazırda bekletme kapalı.")
            : _info.HibernateAfterDcSeconds is int s && s > 0 ? Trf("Pildeyken {0} uykudan sonra hazırda bekletmeye geçiyor.", Fmt.Duration(TimeSpan.FromSeconds(s)))
            : Tr("Pildeyken hiçbir zaman kendiliğinden hazırda bekletmeye geçmiyor; uzun uykularda pil bitebilir.");
        tb.Inlines.Add(new Run(hib) { Foreground = (Brush)Application.Current.FindResource("TextSecondary") });
        return new Border { Style = (Style)Application.Current.FindResource("Card"), Child = tb };
    }
}
