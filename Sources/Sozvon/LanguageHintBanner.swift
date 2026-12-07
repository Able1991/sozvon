import SozvonCore
import SwiftUI

extension SpeechLanguage {
    /// "на английском": how the hint says what the call sounded like.
    var inLanguage: String {
        switch self {
        case .ru: return L("на русском")
        case .en: return L("на английском")
        case .uk: return L("на украинском")
        case .de: return L("на немецком")
        case .es: return L("на испанском")
        case .auto: return ""
        }
    }

    /// "английский": a language inside a sentence.
    var lowerTitle: String {
        switch self {
        case .ru: return L("русский")
        case .en: return L("английский")
        case .uk: return L("украинский")
        case .de: return L("немецкий")
        case .es: return L("испанский")
        case .auto: return ""
        }
    }
}

/// The card's quiet notice when one language was set but the call sounded like another: transcribe it again
/// with both, add the language to Settings so later calls detect it, or "×" for good.
struct LanguageHintBanner: View {
    let hint: LanguageHint
    /// Settings already detect the heard language (or any): no "Add to Settings".
    let inSettings: Bool
    var onTranscribe: () -> Void
    var onAddToSettings: () -> Void
    var onDismiss: () -> Void

    var body: some View {
        SZBanner(L("Похоже, звонок %@.", hint.heard.inLanguage), L("Расшифровано как %@.", hint.set.lowerTitle)) {
            if !inSettings {
                Button(L("Добавить %@", hint.heard.lowerTitle), action: onAddToSettings)
                    .controlSize(.small)
                    .fixedSize()
                    .help(L("Добавить %@ в языки звонков в настройках: следующие звонки сами определят язык", hint.heard.lowerTitle))
            }
            Button(L("Расшифровать заново"), action: onTranscribe)
                .controlSize(.small)
                .fixedSize()
                .help(L("Расшифровать этот звонок с языками %@ и %@", hint.set.lowerTitle, hint.heard.lowerTitle))
                .accessibilityIdentifier("language-hint-retranscribe")
            Button(action: onDismiss) {
                Image(systemName: "xmark")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(SZ.label2)
                    .frame(width: 20, height: 20)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(L("Больше не предлагать для этого звонка"))
            .accessibilityLabel(L("Больше не предлагать для этого звонка"))
        }
    }
}
