"""Minimal MCP server for an agent to transfer its work item in Azure DevOps."""
import base64
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

organization, project, item_id, allowed = sys.argv[1:]
allowed = json.loads(allowed)
with open('/tmp/aifactory-ado-pat', encoding='utf-8') as secret:
    token = secret.read()
base = 'https://dev.azure.com/{}/{}/_apis/wit/workitems/{}?api-version=7.1'.format(
    urllib.parse.quote(organization, safe=''), urllib.parse.quote(project, safe=''), item_id)
authorization = 'Basic ' + base64.b64encode((':' + token).encode()).decode()


def update(target):
    if target not in allowed:
        raise ValueError('Target is not allowed for this agent.')
    for _ in range(3):
        request = urllib.request.Request(base, headers={'Authorization': authorization})
        with urllib.request.urlopen(request, timeout=30) as response:
            item = json.load(response)
        current = item['fields'].get('System.Tags')
        tags = [tag.strip() for tag in (current or '').split(';') if tag.strip() and not tag.strip().lower().startswith('ai-factory:')]
        tags.append('ai-factory:' + target)
        patch = [{'op': 'test', 'path': '/rev', 'value': item['rev']},
                 {'op': 'add' if current is None else 'replace', 'path': '/fields/System.Tags', 'value': '; '.join(tags)}]
        request = urllib.request.Request(base, data=json.dumps(patch).encode(), method='PATCH',
            headers={'Authorization': authorization, 'Content-Type': 'application/json-patch+json'})
        try:
            with urllib.request.urlopen(request, timeout=30):
                return 'Work item assigned to ' + target
        except urllib.error.HTTPError as error:
            if error.code not in (400, 409, 412):
                raise
    raise RuntimeError('Could not update work item after concurrent changes.')


def dispatch(message):
    method = message.get('method')
    if method == 'initialize':
        return {'protocolVersion': '2024-11-05', 'capabilities': {'tools': {}}, 'serverInfo': {'name': 'ado-handoff', 'version': '1.0'}}
    if method == 'tools/list':
        return {'tools': [{'name': 'handoff_work_item', 'description': 'Set the work item current-agent tag before handing off.',
            'inputSchema': {'type': 'object', 'properties': {'target': {'type': 'string', 'enum': allowed}},
                            'required': ['target'], 'additionalProperties': False}}]}
    if method == 'tools/call':
        try:
            params = message['params']
            if params['name'] != 'handoff_work_item' or set(params['arguments']) != {'target'}:
                raise ValueError('Invalid tool call.')
            result = update(params['arguments']['target'])
            return {'content': [{'type': 'text', 'text': result}]}
        except Exception as error:
            return {'content': [{'type': 'text', 'text': str(error)}], 'isError': True}
    raise ValueError('Unknown method')


for line in sys.stdin:
    try:
        message = json.loads(line)
        if 'id' not in message:
            continue
        result = dispatch(message)
        print(json.dumps({'jsonrpc': '2.0', 'id': message['id'], 'result': result}), flush=True)
    except Exception:
        print(json.dumps({'jsonrpc': '2.0', 'id': message.get('id'), 'error': {'code': -32603, 'message': 'Handoff tool error'}}), flush=True)
