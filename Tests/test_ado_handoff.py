"""Exercise the Azure DevOps handoff tool without a live work item."""
import io
import json
import pathlib
import runpy
import sys
import unittest
from unittest.mock import patch


class HandoffToolTests(unittest.TestCase):
    def setUp(self):
        script = pathlib.Path(__file__).resolve().parents[1] / 'CLI' / 'ado_handoff.py'
        with patch.object(sys, 'argv', [str(script), 'org', 'project', '42', '["implementer"]']), \
                patch.object(sys, 'stdin', io.StringIO()), \
                patch('builtins.open', return_value=io.StringIO('fake-pat')):
            self.tool = runpy.run_path(str(script))

    def test_tool_advertises_only_allowed_target(self):
        tools = self.tool['dispatch']({'method': 'tools/list'})['tools']
        self.assertEqual(tools[0]['inputSchema']['properties']['target']['enum'], ['implementer'])

    def test_rejects_disallowed_target_without_network_request(self):
        with patch('urllib.request.urlopen') as request:
            response = self.tool['dispatch']({'method': 'tools/call', 'params': {
                'name': 'handoff_work_item', 'arguments': {'target': 'other'}}})
        self.assertTrue(response['isError'])
        request.assert_not_called()

    def test_replaces_agent_tags_and_preserves_other_tags_with_revision_guard(self):
        item = {'rev': 7, 'fields': {'System.Tags': 'ai-factory; other; ai-factory:planner'}}
        responses = [io.BytesIO(json.dumps(item).encode()), io.BytesIO(b'{}')]
        with patch('urllib.request.urlopen', side_effect=responses) as request:
            response = self.tool['dispatch']({'method': 'tools/call', 'params': {
                'name': 'handoff_work_item', 'arguments': {'target': 'implementer'}}})
        self.assertNotIn('isError', response)
        patch_request = request.call_args_list[1].args[0]
        self.assertEqual(patch_request.get_method(), 'PATCH')
        self.assertEqual(json.loads(patch_request.data), [
            {'op': 'test', 'path': '/rev', 'value': 7},
            {'op': 'replace', 'path': '/fields/System.Tags', 'value': 'ai-factory; other; ai-factory:implementer'},
        ])


if __name__ == '__main__':
    unittest.main()
