import Foundation

/// One language was set for a call, but the engine heard another one (call.json `language_hint`, written by
/// `process_call.py` when only one language is allowed). The call card offers to transcribe it again with both,
/// or to add the language to Settings.
public struct LanguageHint: Equatable, Sendable {
    public static let key = "language_hint"
    /// "×" on the hint: never shown again for this call.
    public static let dismissedKey = "language_hint_dismissed"

    /// The language the call was transcribed in.
    public var set: SpeechLanguage
    /// The language it sounded like.
    public var heard: SpeechLanguage

    public init(set: SpeechLanguage, heard: SpeechLanguage) {
        self.set = set
        self.heard = heard
    }

    /// The hint of a call.json, or nil: none written, dismissed, or the call's languages already include the
    /// heard one or detect any language (changed after the run, which a new run would act on).
    public init?(call: [String: Any]) {
        guard (call[Self.dismissedKey] as? Bool) != true,
              let o = call[Self.key] as? [String: Any],
              let set = (o["set"] as? String).flatMap(SpeechLanguage.init(rawValue:)), set != .auto,
              let heard = (o["heard"] as? String).flatMap(SpeechLanguage.init(rawValue:)), heard != .auto,
              heard != set else { return nil }
        if let raw = call["languages"] as? String {
            let langs = SpeechLanguage.parse(raw)
            if langs.isEmpty || langs.contains(heard) { return nil }
        }
        self.init(set: set, heard: heard)
    }

    /// The languages to transcribe the call again with: the ones it has plus the heard one, in the usual order.
    public func adding(to languages: [SpeechLanguage]) -> [SpeechLanguage] {
        let base = languages.isEmpty ? [set] : languages
        return base.contains(heard) ? base : SpeechLanguage.toggling(heard, in: base)
    }
}
