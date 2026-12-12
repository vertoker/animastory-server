import concurrent.futures
import hashlib
import os
import secrets
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
size = 128 * 1024 * 1024
chunk = bytes((i % 251 for i in range(768 * 1024)))
h = hashlib.sha256()
for pos in range(0, size, len(chunk)):
    h.update(chunk[:min(len(chunk), size - pos)])
digest = h.hexdigest()
token = secrets.token_hex(32)
env = os.environ.copy()
env['ANIMASTORY_TOKEN'] = token
storage = tempfile.TemporaryDirectory(prefix='animastory-media-load-')
env['ANIMASTORY_DATA'] = storage.name
with socket.socket() as check:
    check.bind(('127.0.0.1', 5087))

def start_server():
    return subprocess.Popen(['dotnet', sys.argv[1]], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
server = start_server()
url = 'http://127.0.0.1:5087/api/projects/media-load/media/' + digest

def req(method, url=url, data=None, headers=None):
    headers = headers or {}
    r = urllib.request.Request(url, data=data, method=method, headers={'Authorization': 'Bearer ' + token, **headers})
    try:
        with urllib.request.urlopen(r, timeout=30) as resp:
            return (resp.status, dict(resp.headers), resp.read())
    except urllib.error.HTTPError as ex:
        return (ex.code, dict(ex.headers), ex.read())

def patch(offset, data, total=size, url=url):
    return req('PATCH', url, data, {'Content-Type': 'application/offset+octet-stream', 'Upload-Offset': str(offset), 'Upload-Length': str(total)})
try:
    for _ in range(100):
        try:
            if req('GET', 'http://127.0.0.1:5087/health')[0] == 200:
                break
        except OSError:
            time.sleep(0.1)
    else:
        raise Exception('Server not ready')
    t = time.monotonic()
    wrong = 'http://127.0.0.1:5087/api/projects/media-load/media/' + '0' * 64
    status, headers, _ = patch(0, b'wrong', 5, wrong)
    if not (status == 422 and headers['Upload-Offset'] == '0'):
        raise Exception('Wrong hash was not rejected')
    status, headers, _ = patch(0, chunk)
    if not (status == 204 and int(headers['Upload-Offset']) == len(chunk)):
        raise Exception('Wrong offset after first chunk')
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        results = list(pool.map(lambda _: patch(len(chunk), chunk), range(2)))
    if sorted((x[0] for x in results)) != [204, 409]:
        raise Exception('Concurrent writes did not conflict')
    server.terminate()
    server.wait(timeout=10)
    server = start_server()
    for _ in range(100):
        try:
            if req('GET', 'http://127.0.0.1:5087/health')[0] == 200:
                break
        except OSError:
            time.sleep(0.1)
    else:
        raise Exception('Server restart failed')
    status, headers, _ = req('HEAD')
    pos = int(headers['Upload-Offset'])
    if pos != 2 * len(chunk):
        raise Exception('Offset lost after server restart')
    while pos < size:
        data = chunk[:min(len(chunk), size - pos)]
        status, headers, _ = patch(pos, data)
        if status != 204:
            raise Exception('Upload failed')
        pos += len(data)
    if headers['Upload-Complete'] != '1':
        raise Exception('Upload not complete')
    status, headers, data = req('GET', headers={'Range': 'bytes=1024-2047'})
    if not (status == 206 and headers['Content-Range'] == f'bytes 1024-2047/{size}' and (data == chunk[1024:2048])):
        raise Exception('Range failed')
    request = urllib.request.Request(url, headers={'Authorization': 'Bearer ' + token})
    received = hashlib.sha256()
    count = 0
    with urllib.request.urlopen(request, timeout=30) as response:
        while (data := response.read(1024 * 1024)):
            received.update(data)
            count += len(data)
    if not (count == size and received.hexdigest() == digest):
        raise Exception('Downloaded hash mismatch')
    print(f'PASS 128 MiB resumed, concurrent offset conflict, wrong hash, byte range and final SHA256; {time.monotonic() - t:.2f}s')
finally:
    server.terminate()
    server.wait(timeout=10)
    storage.cleanup()
