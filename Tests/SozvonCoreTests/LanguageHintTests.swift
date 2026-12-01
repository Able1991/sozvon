import XCTest
@testable import SozvonCore

final class LanguageHintTests: XCTestCase {
    func hint(_ extra: [String: Any] = [:]) -> [String: Any] {
        ["language_hint": ["set": "ru", "heard": "en"], "languages": "ru"].merging(extra) { $1 }
    }

    func testReadsTheHint() {
        XCTAssertEqual(LanguageHint(call: hint()), LanguageHint(set: .ru, heard: .en))
    }

    func testNoHintWithoutTheKey() {
        XCTAssertNil(LanguageHint(call: ["languages": "ru"]))
    }

    func testDismissedHintIsGone() {
        XCTAssertNil(LanguageHint(call: hint([LanguageHint.dismissedKey: true])))
    }

    func testLanguagesChangedAfterTheRunHideTheHint() {
        XCTAssertNil(LanguageHint(call: hint(["languages": "ru,en"])))
        XCTAssertNil(LanguageHint(call: hint(["languages": "auto"])), "detect any: a new run would notice it")
    }

    func testACallWithoutLanguagesStillShowsIt() {
        var c = hint()
        c["languages"] = nil
        XCTAssertNotNil(LanguageHint(call: c))
    }

    func testBrokenValuesGiveNoHint() {
        XCTAssertNil(LanguageHint(call: ["language_hint": ["set": "ru", "heard": "ru"]]))
        XCTAssertNil(LanguageHint(call: ["language_hint": ["set": "ru", "heard": "klingon"]]))
        XCTAssertNil(LanguageHint(call: ["language_hint": "en"]))
    }

    func testAddingKeepsTheCanonicalOrder() {
        let h = LanguageHint(set: .ru, heard: .en)
        XCTAssertEqual(h.adding(to: [.ru]), [.ru, .en])
        XCTAssertEqual(h.adding(to: []), [.ru, .en])
        XCTAssertEqual(LanguageHint(set: .en, heard: .ru).adding(to: [.en]), [.ru, .en])
        XCTAssertEqual(h.adding(to: [.ru, .en]), [.ru, .en])
    }
}
