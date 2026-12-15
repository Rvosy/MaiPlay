using MaiPlay.Core;

namespace MaiPlay.Rendering;

public enum JudgementFamily { BigP, SmallP, Great, Good, Miss }

// Grade-to-sprite mappings follow MajdataPlay dc19722, JudgeTextDisplayer and SlideOK (GPL-3.0).
public static class JudgementDisplay
{
    public static JudgementFamily Family(AchievementGrade grade) => grade == AchievementGrade.Perfect ? JudgementFamily.BigP
        : PlaybackEvent.KindFor(grade) switch
        {
            PlaybackEventKind.Perfect => JudgementFamily.SmallP,
            PlaybackEventKind.Great => JudgementFamily.Great,
            PlaybackEventKind.Good => JudgementFamily.Good,
            _ => JudgementFamily.Miss
        };

    public static string NoteLabel(ChartNote note)
    {
        var name = note.Kind == NoteKind.Slide ? "星星" : note.IsStar ? "星头" : note.Kind.ToString();
        if (!note.IsBreak) return name;
        return note.Kind == NoteKind.Slide || note.IsStar ? $"绝赞{name}" : $"绝赞 {name}";
    }

    public static string Label(AchievementGrade grade) => grade switch
    {
        AchievementGrade.Perfect => "大P",
        AchievementGrade.FastPerfect2nd or AchievementGrade.LatePerfect2nd => "小P 2nd",
        AchievementGrade.FastPerfect3rd or AchievementGrade.LatePerfect3rd => "小P 3rd",
        AchievementGrade.FastGreat2nd or AchievementGrade.LateGreat2nd => "GREAT 2nd",
        AchievementGrade.FastGreat3rd or AchievementGrade.LateGreat3rd => "GREAT 3rd",
        AchievementGrade.TooFast => "TOO FAST",
        _ => PlaybackEvent.KindFor(grade).ToString().ToUpperInvariant()
    };

    public static string Timing(PlaybackEvent result) => Family(result.Grade) is JudgementFamily.BigP or JudgementFamily.Miss ? ""
        : result.IsFast ? "FAST" : result.IsLate ? "LATE" : "";

    public static string JudgeSprite(ChartNote note, AchievementGrade grade)
    {
        if (note.IsBreak)
        {
            var score = grade switch
            {
                AchievementGrade.Perfect => 2600,
                AchievementGrade.FastPerfect2nd or AchievementGrade.LatePerfect2nd => 2550,
                AchievementGrade.FastPerfect3rd or AchievementGrade.LatePerfect3rd => 2500,
                AchievementGrade.FastGreat or AchievementGrade.LateGreat => 2000,
                AchievementGrade.FastGreat2nd or AchievementGrade.LateGreat2nd => 1500,
                AchievementGrade.FastGreat3rd or AchievementGrade.LateGreat3rd => 1250,
                AchievementGrade.FastGood or AchievementGrade.LateGood => 1000,
                _ => 0
            };
            return $"JudgeTextSkins/judge_text_break_{score}.png";
        }
        var name = grade == AchievementGrade.Perfect ? "cPerfect" : PlaybackEvent.KindFor(grade).ToString().ToLowerInvariant();
        return $"JudgeTextSkins/judge_text_{name}.png";
    }

    public static string SlideSprite(string shape, AchievementGrade grade) => grade switch
    {
        AchievementGrade.Perfect => $"SlideOKSkins/just_{shape}.png",
        AchievementGrade.FastPerfect2nd or AchievementGrade.FastPerfect3rd => $"SlideOKSkins/just_{shape}_fast_p.png",
        AchievementGrade.LatePerfect2nd or AchievementGrade.LatePerfect3rd => $"SlideOKSkins/just_{shape}_late_p.png",
        AchievementGrade.FastGreat or AchievementGrade.FastGreat2nd or AchievementGrade.FastGreat3rd => $"SlideOKSkins/just_{shape}_fast_gr.png",
        AchievementGrade.LateGreat or AchievementGrade.LateGreat2nd or AchievementGrade.LateGreat3rd => $"SlideOKSkins/just_{shape}_late_gr.png",
        AchievementGrade.FastGood => $"SlideOKSkins/just_{shape}_fast_gd.png",
        AchievementGrade.LateGood => $"SlideOKSkins/just_{shape}_late_gd.png",
        AchievementGrade.TooFast => $"SlideOKSkins/toofast_{shape}.png",
        _ => $"SlideOKSkins/miss_{shape}.png"
    };
}
