# SDD ledger — plan: docs/superpowers/plans/2026-11-24-id-recognition-linking.md
Spec: PRD 워크플로우 3 + 완료 기준
Pre-flight: T1 GrayImage→T2,T4; T3 FieldParser→T4; T4 SubmissionReading→T6; T5 LinkPlanner/LinkRepository→T6 consistent.
Task 0: Ruling: model files vendored in repo (13MB, Apache 2.0, SHA-256 pinned in NOTICE.md) instead of download-on-first-run — offline install and tests need it — cost: repo size
Task 1: complete (commits 5fc5c67..d83a9e8, tests: dotnet test tests/OcrMasterpiece.Infrastructure.Tests → 통과!  - 실패:     0, 통과:    53, 건너뜀:     0, 전체:    53, 기간: 3 s - OcrMasterpiece.Infrastructure.Tests.dll (net10.0))
Task 2: complete (commits d83a9e8..4b8a61c, tests: dotnet test tests/OcrMasterpiece.Infrastructure.Tests → 통과!  - 실패:     0, 통과:    57, 건너뜀:     0, 전체:    57, 기간: 2 s - OcrMasterpiece.Infrastructure.Tests.dll (net10.0))
Task 3: Ruling: student number takes the first 4–5 digit run (not longest) — longer runs are rejected as non-student-numbers — cost: none
Task 3: complete (commits 4b8a61c..b189a29, tests: dotnet test tests/OcrMasterpiece.Core.Tests → 통과!  - 실패:     0, 통과:   113, 건너뜀:     0, 전체:   113, 기간: 40 ms - OcrMasterpiece.Core.Tests.dll (net10.0))
Task 4: Ruling: Clean also whitens ±2 px around table lines and treats <20 ink pixels as blank — antialiased border residue was read as '•' on empty fields — cost: strokes touching a border may lose 2 px
Task 4: complete (commits b189a29..943afaa, tests: dotnet test tests/OcrMasterpiece.Infrastructure.Tests → 통과!  - 실패:     0, 통과:    62, 건너뜀:     0, 전체:    62, 기간: 3 s - OcrMasterpiece.Infrastructure.Tests.dll (net10.0))
Task 5: Ruling: stats live in Core LinkStats.From(links) with ManualDecisions (teacher decided without an auto suggestion) and AutoChangedByTeacher (오연결); repository exposes List, VM computes stats over current first pages — cost: none
Task 5: Ruling: duplicate/confirmed-elsewhere auto links are demoted to NeedsReview but keep AutoStudentId as the suggestion — cost: a teacher confirming a different student counts as 오연결
Task 5: complete (commits 943afaa..e495bd9, tests: dotnet test → 통과!  - 실패:     0, 통과:    48, 건너뜀:     0, 전체:    48, 기간: 4 s - OcrMasterpiece.App.Tests.dll (net10.0))
Task 6: Ruling: reader injected as Func<ISubmissionReader> (interface extracted from IdFieldReader) and created lazily on first recognition so a missing model only affects this tab — cost: none
Task 6: Ruling: rerun skips submissions the teacher already decided (Confirmed/Unresolved) instead of re-reading them — faster, plan keeps them anyway — cost: their stored reading is not refreshed
Task 6: Ruling: added EndToEndLinkingTests (real model on synthetic JPG worksheets) and linking.png render — MainViewModel test edits were compiled RED together with the implementation — cost: none
Task 6: complete (commits e495bd9..3c8220f, tests: dotnet test tests/OcrMasterpiece.App.Tests → 통과!  - 실패:     0, 통과:    57, 건너뜀:     0, 전체:    57, 기간: 5 s - OcrMasterpiece.App.Tests.dll (net10.0))
Final: fixed I3 duplicate detection missed skipped/untouched pages — Confirmed_on_skipped_page_blocks_new_auto, Untouched_auto_colliding_with_new_auto_are_both_demoted RED→GREEN
Final: regraded minor→important and fixed demoted suggestion counted as 오연결 — Demoted_suggestion_changed_by_teacher_is_not_an_auto_error RED→GREEN (AutoApplied flag; persistence still TODO)
TODO (fix pass not finished): C1 multi-region disagreement conflict; C2 recognition upsert must not overwrite Confirmed/Unresolved (conditional upsert); persist AutoApplied (migration v7) and pass currentFirstPages from LinkingViewModel; I4 '{}' reading NRE; I5 per-submission image errors; I6 dict line count validation; I7 grade only from explicit 학년 marker; I8 EXIF-consistent preview crop; I9 incomplete 2-page groups need review + filter
Final: fixed C2 (repo half) recognition overwrote teacher decision — Recognition_upsert_does_not_overwrite_teacher_decision RED→GREEN (conditional ON CONFLICT ... WHERE)
Final: fixed AutoApplied persistence — Auto_applied_round_trips_and_survives_confirm RED→GREEN (schema v7)
Final: fixed C1 (reader half) same-kind regions disagree — Disagreeing_regions_of_same_kind_are_conflicts RED→GREEN
Final: fixed I7 class-only field read as grade — Class_only_field_is_not_read_as_grade RED→GREEN (FieldParser.MarkedGrade)
Final: fixed I6 corrupt dictionary accepted — Dictionary_not_matching_model_is_rejected RED→GREEN
Final: fixed C1 (app half) — Reading_conflicts_block_auto_link RED→GREEN
Final: fixed C2 (app half) — Teacher_decision_during_recognition_is_kept RED→GREEN (UpsertRecognition)
Final: fixed applied-auto stats wiring — Confirming_a_different_student_counts_as_wrong_auto_link RED→GREEN
Final: fixed I4 '{}' reading crash — Confirming_unread_row_then_reload_does_not_crash (passed after repo change stored 'null'; Deserialize also guards null Reading)
Final: fixed I5 one bad image aborted run — Bad_image_marks_only_that_submission RED→GREEN
Final: fixed I9 incomplete 2-page group auto-linked and hidden — Incomplete_two_page_group_needs_review_and_stays_in_filter RED→GREEN
Final: fixed I8 EXIF preview mismatch — Preview_crop_matches_ocr_crop_for_exif_rotated_scan RED→GREEN, suite 260/260
Final: minor (deferred): duplicate configured regions show the first crop for each raw value
Final: minor (deferred): cleanup can erase a long glyph stroke / keep a distant speck in bounds
Final: minor (deferred): parser takes first valid 학번 run, plan said longest (ruling disputed by reviewer)
Final: minor (deferred): punctuation before printed name label prevents stripping
Final: minor (deferred): MainViewModel refreshes Linking once per scan collection notification
