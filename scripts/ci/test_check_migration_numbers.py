"""Unit tests for check-migration-numbers.py (stdlib unittest only).

Run: python -m unittest discover -s scripts/ci -p test_check_migration_numbers.py
"""

import importlib.util
import os
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location(
    "check_migration_numbers", os.path.join(HERE, "check-migration-numbers.py")
)
cmn = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(cmn)

BASE_0001_0002 = {"0001_initial.sql", "0002_second.sql"}


def run_check(base, head, changed=None, allow=frozenset()):
    return cmn.check(set(base), set(head), set(changed or ()), set(allow))


def messages(items):
    return [message for _, message in items]


class CheckRules(unittest.TestCase):
    def test_clean_pr_passes(self):
        errors, warnings = run_check(BASE_0001_0002, BASE_0001_0002 | {"0003_new.sql"})
        self.assertEqual(errors, [])
        self.assertEqual(warnings, [])

    def test_duplicate_number_fails_e2_and_names_both(self):
        head = BASE_0001_0002 | {"0003_a.sql", "0003_b.sql"}
        errors, _ = run_check(BASE_0001_0002, head)
        text = " ".join(messages(errors))
        self.assertIn("E2", text)
        self.assertIn("0003_a.sql", text)
        self.assertIn("0003_b.sql", text)

    def test_out_of_order_fails_e4(self):
        base = {f"{n:04d}_x.sql" for n in range(1, 88)}
        errors, _ = run_check(base, base | {"0050_late.sql"})
        self.assertTrue(any(m.startswith("E4") and "0050_late.sql" in m for m in messages(errors)))
        self.assertIn("0087", " ".join(messages(errors)))

    def test_equal_to_base_max_gives_e4_and_e2(self):
        base = {f"{n:04d}_x.sql" for n in range(1, 88)}
        errors, _ = run_check(base, base | {"0087_again.sql"})
        text = " ".join(messages(errors))
        self.assertIn("E4", text)
        self.assertIn("E2", text)

    def test_gap_is_a_warning_only_and_names_the_missing_number(self):
        head = BASE_0001_0002 | {"0003_a.sql", "0005_b.sql"}
        errors, warnings = run_check(BASE_0001_0002, head)
        self.assertEqual(errors, [])
        self.assertEqual(len(warnings), 1)
        self.assertIn("0004", warnings[0][1])
        self.assertTrue(warnings[0][1].startswith("W1"))

    def test_bad_names_fail_e1(self):
        for bad in ("90_x.sql", "0090_Push.sql"):
            errors, _ = run_check(BASE_0001_0002, BASE_0001_0002 | {bad})
            self.assertTrue(any(m.startswith("E1") for m in messages(errors)), bad)

    def test_deleted_renamed_or_edited_base_file_fails_e3(self):
        # deleted
        errors, _ = run_check(BASE_0001_0002, {"0001_initial.sql"}, changed={"0002_second.sql"})
        self.assertTrue(any(m.startswith("E3") and "0002_second.sql" in m for m in messages(errors)))
        # renamed: the old name is gone, the new one is an added file below the base max
        errors, _ = run_check(BASE_0001_0002, {"0001_initial.sql", "0003_renamed.sql"}, changed={"0002_second.sql"})
        self.assertTrue(any(m.startswith("E3") for m in messages(errors)))
        # edited in place
        errors, _ = run_check(BASE_0001_0002, BASE_0001_0002, changed={"0001_initial.sql"})
        self.assertTrue(any(m.startswith("E3") and "0001_initial.sql" in m for m in messages(errors)))

    def test_allow_file_waives_e3(self):
        errors, _ = run_check(
            BASE_0001_0002, BASE_0001_0002, changed={"0001_initial.sql"}, allow={"0001_initial.sql"}
        )
        self.assertEqual(errors, [])

    def test_old_gaps_inside_base_give_no_warning(self):
        base = {"0001_a.sql", "0005_b.sql", "0009_c.sql"}
        errors, warnings = run_check(base, base | {"0010_d.sql"})
        self.assertEqual(errors, [])
        self.assertEqual(warnings, [])

    def test_read_allow_ignores_comments_and_blank_lines(self):
        import tempfile

        with tempfile.NamedTemporaryFile("w", delete=False, suffix=".txt", encoding="utf-8") as handle:
            handle.write("# header\n\n0001_initial.sql   # reason here\n")
            path = handle.name
        try:
            self.assertEqual(cmn.read_allow(path), {"0001_initial.sql"})
        finally:
            os.remove(path)


class NextFree(unittest.TestCase):
    def test_next_after_base(self):
        self.assertEqual(cmn.next_free(range(1, 88)), 88)

    def test_next_skips_numbers_taken_by_open_prs(self):
        self.assertEqual(cmn.next_free(list(range(1, 88)) + [88, 90, 92]), 93)

    def test_empty_base(self):
        self.assertEqual(cmn.next_free([]), 1)


class Renumber(unittest.TestCase):
    def test_problem_file_moves_to_next_free_above_everything(self):
        base = {f"{n:04d}_x.sql" for n in range(1, 88)}
        head = base | {"0087_a.sql", "0088_b.sql"}
        # 0088_b moves too: left at 0088 it would run before 0087_a's new number 0089.
        self.assertEqual(
            cmn.renumber_plan(base, head), [("0087_a.sql", "0089_a.sql"), ("0088_b.sql", "0090_b.sql")]
        )

    def test_same_number_in_two_added_files_moves_the_later_name(self):
        base = {f"{n:04d}_x.sql" for n in range(1, 88)} | {"0087_base.sql"}
        head = base | {"0088_a.sql", "0088_b.sql"}
        self.assertEqual(cmn.renumber_plan(base, head), [("0088_b.sql", "0089_b.sql")])

    def test_later_additions_move_with_a_moved_one_so_the_run_order_holds(self):
        # main at 0107; the branch adds 0107_create then 0108_alter: both move, in order
        base = {f"{n:04d}_x.sql" for n in range(1, 108)}
        head = base | {"0107_create.sql", "0108_alter.sql"}
        self.assertEqual(
            cmn.renumber_plan(base, head),
            [("0107_create.sql", "0109_create.sql"), ("0108_alter.sql", "0110_alter.sql")],
        )

    def test_duplicate_keeps_the_first_name_and_moves_the_rest_in_order(self):
        base = {f"{n:04d}_x.sql" for n in range(1, 88)}
        head = base | {"0088_a.sql", "0088_b.sql", "0089_c.sql"}
        self.assertEqual(
            cmn.renumber_plan(base, head),
            [("0088_b.sql", "0090_b.sql"), ("0089_c.sql", "0091_c.sql")],
        )

    def test_nothing_to_move_is_an_empty_plan(self):
        self.assertEqual(cmn.renumber_plan(BASE_0001_0002, BASE_0001_0002 | {"0003_a.sql"}), [])

    def test_rewrite_is_boundary_safe(self):
        mapping = {"0088_a": "0089_a"}
        self.assertEqual(cmn.rewrite_text("see 0088_a.sql and 0088_a", mapping), "see 0089_a.sql and 0089_a")
        self.assertEqual(cmn.rewrite_text("00880_a and 0088_ab", mapping), "00880_a and 0088_ab")
        self.assertEqual(cmn.rewrite_text("x0088_a", mapping), "x0088_a")

    def test_rewrite_paths_reports_docs_and_markdown_without_rewriting(self):
        rewrite, reported = cmn.rewrite_paths(
            ["scripts/ci/tested-image.sh", "docs/superpowers/plans/p.md", "README.md", "Kingshot-Utils.Tests/Data/X.cs"]
        )
        self.assertEqual(rewrite, ["scripts/ci/tested-image.sh", "Kingshot-Utils.Tests/Data/X.cs"])
        self.assertEqual(reported, ["docs/superpowers/plans/p.md", "README.md"])

    def test_stem_list_is_resorted_after_a_rewrite(self):
        text = (
            "        var expected = new[]\n"
            "        {\n"
            '            "0086_x",\n'
            '            "0089_a",\n'
            '            "0088_b"\n'
            "        };\n"
        )
        out = cmn.reorder_stem_list(text)
        self.assertEqual(
            out,
            "        var expected = new[]\n"
            "        {\n"
            '            "0086_x",\n'
            '            "0088_b",\n'
            '            "0089_a"\n'
            "        };\n",
        )

    def test_stem_list_keeps_line_endings(self):
        text = '"0002_b",\r\n"0001_a"\r\n'
        self.assertEqual(cmn.reorder_stem_list(text), '"0001_a",\r\n"0002_b"\r\n')


class QueueCase(unittest.TestCase):
    def test_queue_entry_that_took_a_number_above_a_lower_head_number_fails(self):
        # base = the previous queue entry, which already added 0090; this head adds 0088
        base = BASE_0001_0002 | {"0090_taken.sql"}
        errors, _ = run_check(base, base | {"0088_late.sql"})
        self.assertTrue(any(m.startswith("E4") and "0088_late.sql" in m for m in messages(errors)))


if __name__ == "__main__":
    unittest.main()
