"""Discover local game-plugin journals without moving or rewriting originals."""
import json
import os
import re
from pathlib import Path

RECEIVED = Path(__file__).parent/'kayitlar/received'
ARCHIVE = Path(__file__).parent/'kayitlar/Kayitlar'


def network_peer(path):
    """Sender identity from a pit-network-<peer>-<run> file name, else None."""
    match = re.search(r'pit-network-([^-]+)-', Path(path).name)
    return match.group(1) if match else None


def journal_stint(path):
    with Path(path).open(encoding='utf-8') as stream:
        for _ in range(8):
            line = stream.readline(8192)
            if not line:
                break
            event = json.loads(line)
            if isinstance(event, dict) and event.get('kind') == 'stint_start':
                data = event.get('data')
                return data.get('stint_id') if isinstance(data, dict) else None
    return None


class SparseFrames:
    """Rebuild full frames from journals that write only changed fields."""
    def __init__(self):
        self.enabled = False
        self.state = {}

    def apply(self, event):
        if not isinstance(event, dict):
            return {}
        kind = event.get('kind')
        data = event.get('data')
        if kind == 'metadata':
            self.enabled = isinstance(data, dict) and data.get('frame_encoding') == 'changed_fields'
            self.state = {}
        elif kind == 'stint_start':
            self.state = {}
        elif kind == 'frame' and self.enabled and isinstance(data, dict):
            self.state.update(data)
            event['data'] = dict(self.state)
        return event


def stint_server_context(stint):
    if not isinstance(stint, str) or not re.fullmatch(r'[A-Za-z0-9-]{1,96}', stint):
        return {}
    local = os.environ.get('LOCALAPPDATA')
    if not local:
        return {}
    try:
        path = Path(local)/'RCCNetworkBridge'/'stream-contexts'/(stint+'.json')
        event = json.loads(path.read_text(encoding='utf-8'))
        if isinstance(event, dict) and event.get('kind') == 'server_context' and isinstance(event.get('data'), dict):
            return event['data']
        return {}
    except (OSError, ValueError, TypeError):
        return {}


def current_server_context():
    import time
    local = os.environ.get('LOCALAPPDATA')
    if not local:
        return {}
    try:
        value = json.loads((Path(local)/'RCCNetworkBridge'/'current-session.json').read_text(encoding='utf-8'))
        if not isinstance(value, dict):
            return {}
        updated = value.get('updated_unix_ms', 0)
        if isinstance(updated, (int, float)) and 0 <= time.time()*1000-updated <= 5000:
            return {'server_recording_id': value.get('server_recording_id', '')}
    except (OSError, ValueError, TypeError):
        pass
    return {}


def received_recordings():
    paths = list(RECEIVED.glob('pit-*.jsonl')) if RECEIVED.is_dir() else []
    local = os.environ.get('LOCALAPPDATA')
    folder = Path(local)/'RCCNetworkBridge'/'received' if local else None
    candidates = list(folder.glob('pit-network-*.jsonl')) if folder and folder.is_dir() else []
    if (ARCHIVE/'Gelenler').is_dir():
        candidates += (ARCHIVE/'Gelenler').rglob('*pit-network-*.jsonl')
    latest = {}
    for path in candidates:
        try:
            stint = journal_stint(path)
            peer = network_peer(path)
            key = (peer, stint or path.name)
            size = path.stat().st_size
            if key not in latest or size > latest[key][0]:
                latest[key] = (size, path)
        except (OSError, ValueError, IndexError):
            continue
    paths += [item[1] for item in latest.values()]
    return paths


def plugin_recordings(archived=True):
    local = os.environ.get('LOCALAPPDATA')
    folder = Path(local)/'RCCPitRecorder' if local else None
    paths = list(folder.glob('pit-*.jsonl')) if folder and folder.is_dir() else []
    if archived and (ARCHIVE/'Benim').is_dir():
        paths += (ARCHIVE/'Benim').rglob('*pit-*.jsonl')
    return paths


def is_plugin_recording(path):
    if 'pit-' not in Path(path).name:
        return False
    try:
        with Path(path).open(encoding='utf-8') as stream:
            first = json.loads(stream.readline())
        if not isinstance(first, dict) or first.get('kind') != 'metadata':
            return False
        data = first.get('data')
        return isinstance(data, dict) and str(data.get('source', '')).startswith('RCCPitRecorder ')
    except (OSError, ValueError, TypeError):
        return False
