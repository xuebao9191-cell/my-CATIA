# /// script
# requires-python = ">=3.10"
# dependencies = ["mcp==1.30.0", "jsonschema>=4.20"]
# ///
"""Exercise both real transports with the official MCP SDK. CATIA is opt-in."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import socket
import subprocess
import tempfile
from contextlib import asynccontextmanager
from datetime import timedelta

import anyio
import httpx
from jsonschema import Draft202012Validator
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client
from mcp.client.streamable_http import streamable_http_client

APP = Path(__file__).resolve().parents[1]
PARAM = APP/'CatiaParametricMcp.exe'
GENERAL = APP/'CatiaMcpServer.exe'
WING = '06_surface_two_panel_wing'
SEAT = '05_surface_seat'
TOOL = 'catia_param_'
PARAM_NAMES = {TOOL+x for x in ('templates','validate','preview','build','batch','view','inspect','derive','compare')}


def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


@asynccontextmanager
async def local_http(exe):
    with socket.socket() as probe:
        probe.bind(('127.0.0.1', 0))
        port = probe.getsockname()[1]
    url = f'http://127.0.0.1:{port}'
    process = subprocess.Popen([exe,'--http','--port',str(port)], creationflags=subprocess.CREATE_NO_WINDOW,
                               stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    try:
        async with httpx.AsyncClient(trust_env=False, timeout=15) as client:
            with anyio.fail_after(12):
                while True:
                    if process.poll() is not None:
                        raise RuntimeError(process.stderr.read().decode('utf-8', 'replace'))
                    try:
                        status = (await client.get(url+'/health')).raise_for_status().json()
                        break
                    except httpx.ConnectError:
                        await anyio.sleep(.1)
            assert status['status'] == 'ok' and status['tools_count'] == 9, status
            assert (await client.get(url+'/mcp')).status_code == 405
            assert (await client.post(url+'/mcp', content='{}')).status_code == 415
            assert (await client.post(url+'/mcp', json={}, headers={'Origin': 'https://example.invalid'})).status_code == 403
            message = {'jsonrpc':'2.0','method':'notifications/initialized'}
            r = await client.post(url+'/mcp',json=message)
            assert r.status_code == 202 and not r.content
            async with streamable_http_client(url+'/mcp', http_client=client, terminate_on_close=False) as (rx,tx,_):
                async with ClientSession(rx,tx) as session:
                    yield session
    finally:
        if process.poll() is None:
            process.terminate()
        process.wait(timeout=10)
        process.stderr.close()


@asynccontextmanager
async def local_stdio(exe, *args):
    server = StdioServerParameters(command=str(exe),args=list(args))
    async with stdio_client(server) as streams, ClientSession(*streams) as session:
        yield session


async def call(session, name, *, fail=None, image=False, **kwargs):
    result = await session.call_tool(name, kwargs, read_timeout_seconds=timedelta(minutes=10))
    text = result.content[0].text
    if fail:
        assert result.isError and fail in text, (fail,text)
        return
    assert not result.isError, text
    data = json.loads(text)
    assert data == result.structuredContent, name
    if image:
        item = result.content[1]
        raw = base64.b64decode(item.data, validate=True)
        assert item.type == 'image' and item.mimeType == 'image/png'
        assert raw.startswith(b'\x89PNG\r\n\x1a\n') and len(raw)>3000
        assert int.from_bytes(raw[16:20], 'big') == data['width'] and int.from_bytes(raw[20:24], 'big') == data['height']
    else:
        assert len(result.content) == 1
    return data


async def exercise(exe, session, read_only=False):
    hello = await session.initialize()
    assert hello.serverInfo.name == ('catia-parametric' if exe == PARAM else 'catia-v5-mcp')
    await session.send_ping()
    result = await session.list_tools()
    tools = {t.name for t in result.tools}
    assert 'catia_run_catscript' not in tools
    for tool in result.tools:
        Draft202012Validator.check_schema(tool.inputSchema)
        if read_only:
            assert tool.annotations.readOnlyHint is True
    if read_only:
        assert len(tools) == (6 if exe == PARAM else 3)
        await call(session, TOOL+'build' if exe == PARAM else 'catia_build_part', fail='未提供')
    else:
        assert len(tools) == 9
    if exe == PARAM:
        if not read_only:
            assert tools == PARAM_NAMES
        data = await call(session, TOOL+'templates')
        preview = await call(session, TOOL+'preview', template=WING, parameters_mm={'tip_span':6300}, image=True)
        assert preview['kind']=='input_diagram' and preview['parameters_mm']['tip_span']==6300
        table = await call(session, TOOL+'validate',csv_path=str(APP/'examples/wing_variants.csv'))
        assert [x['parameters_mm']['tip_span'] for x in table['rows']] == [6000,6300]
        await call(session, TOOL+'validate', template=WING,part_name='Bad',parameters_mm={'tip_span':2400},fail='break_span')
    else:
        data = await call(session, 'catia_list_templates')
    assert {WING, SEAT} <= {x['template'] for x in data['templates']}
    print(hello.serverInfo.name, hello.protocolVersion, 'read-only' if read_only else 'full', len(tools), flush=True)


def configurations(exe):
    key = 'catia-parametric' if exe == PARAM else 'catia-v5'
    for args in ([], ['--read-only']):
        def render(fmt):
            return subprocess.check_output([exe, *args, '--print-config', fmt], encoding='utf-8', timeout=10)
        entry = json.loads(render('json'))['mcpServers'][key]
        assert Path(entry['command']).samefile(exe) and entry['args'] == args
        toml = render('codex')
        assert '[mcp_servers.' + key + ']' in toml
        for field, value in entry.items():
            assert field + ' = ' + json.dumps(value, ensure_ascii=False) in toml
    for flags in (['--read-only','--allow-scripts'],['--http','--allow-scripts'],['--http','--port','0']):
        rejected = subprocess.run([exe, *flags],input=b'', capture_output=True,timeout=5)
        assert rejected.returncode==2, (exe,flags)


async def invalid_args(tmp):
    d = Path(tmp)
    (d/'Existing.CATPart').write_bytes(b'keep')
    async with local_stdio(PARAM) as s:
        await s.initialize()
        for error, args in [
            ('有效',{}),('不能',{'part_name':'CON'}),('路径',{'part_name':'../test'}),
            ('参数',{'part_name':'A','parameters_mm':{'aa':1}}),
            ('毫米',{'part_name':'A','parameters_mm':{'tip_span':'6000'}}),
            ('毫米',{'part_name':'A','parameters_mm':{'tip_span':True}}),
            ('未知字段',{'part_name':'A','options':{}}),
            ('重复',{'variants':[{'part_name':'A-B'},{'part_name':'a_B'}]}),
            ('第 2 组',{'variants':[{'part_name':'A'},{'part_name':'B','parameters_mm':{'tip_span':2200}}]}),
            ('已存在',{'part_name':'Existing'}),
            ('混用',{'csv_path':str(APP/'examples/wing_variants.csv')})
        ]:
            await call(s, TOOL+'validate', template=WING, output_dir=str(d), **args, fail=error)
        await call(s, TOOL+'batch',template=WING, variants=[{'part_name':'Test'},{'part_name':'Existing'}],
                   output_dir=str(d),fail='已存在')
        await call(s, TOOL+'inspect',source_path='relative.CATPart',fail='绝对路径')
        await call(s, TOOL+'view',source_path=str(d/'Existing.CATPart'),view='unknown',fail='视角')
        await call(s, 'catia_run_catscript', fail='未提供')
    assert list(d.iterdir())==[d/'Existing.CATPart'] and (d/'Existing.CATPart').read_bytes()==b'keep'


async def live(output):
    output.mkdir(parents=True,exist_ok=False)
    async with local_stdio(PARAM) as s:
        await exercise(PARAM,s)
        async def step(name,tag=None,**kwargs):
            data=await call(s, TOOL+name, **kwargs)
            if data:
                with (output/((tag or name)+'.json')).open('x',encoding='utf8') as out:
                    json.dump(data,out,indent=2,ensure_ascii=False)
            return data

        opts={'output_dir':str(output)}
        batch=await step('batch',csv_path=str(APP/'examples/wing_variants.csv'),**opts)
        assert batch['count']==2 and all(Path(x['plan_path']).is_file() for x in batch['rows'])
        source, fresh = [x['part_path'] for x in batch['rows']]
        original=digest(source)
        inspect=await step('inspect',source_path=source)
        assert inspect['relation_count']==9 and len(inspect['feature_tree'])>=2
        await step('derive', source_path=source, part_name='Invalid', parameters_mm={'tip_span':2200},fail='break_span',**opts)
        assert not (output/'Invalid.CATPart').exists()
        derived=await step('derive',source_path=source,part_name='Wing_Derived',parameters_mm={'tip_span':6300},**opts)
        await step('view',image=True,source_path=derived['part_path'],view='top')
        diff=await step('compare',before_path=source,after_path=derived['part_path'])
        assert diff['changes_mm']['tip_span']['delta']==300 and diff['delta_area_mm2']>0
        assert diff['before_relations']==diff['after_relations']==9 and digest(source)==original
        match=await step('compare','wing_fresh_vs_derived',before_path=fresh,after_path=derived['part_path'])
        assert not match['changes_mm'] and abs(match['delta_area_mm2'])<1, match
        built=await step('build',template=SEAT,part_name='Seat_560',**opts)
        source=built['rows'][0]['part_path']
        original=digest(source)
        seat=await step('derive','seat_derived',source_path=source,part_name='Seat_610',
                        parameters_mm={'seat_width':610,'shell_thickness':12},**opts)
        diff=await step('compare','seat_delta',before_path=source,after_path=seat['part_path'])
        assert diff['before_relations']==diff['after_relations']>0 and len(diff['outputs'])==4
        assert diff['delta_volume_mm3']>0 and digest(source)==original
        assert diff['changes_mm']['seat_width']['delta']==50 and diff['changes_mm']['shell_thickness']['delta']==3
        assert not any(output.glob('*.nc'))
    print('CATIA SDK live tests passed',flush=True)


async def main(directory):
    if directory:
        await live(directory.resolve())
        return
    for exe in [PARAM,GENERAL]:
        configurations(exe)
        for args in ([],['--read-only']):
            async with local_stdio(exe,*args) as s:
                await exercise(exe,s,bool(args))
        async with local_http(exe) as s:
            await exercise(exe,s)
        print(exe.name,'stdio + HTTP passed')
    with tempfile.TemporaryDirectory() as tmp:
        await invalid_args(tmp)
    print('MCP SDK transport and input tests passed',flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--catia',type=Path,help='New directory for opt-in live tests')
    anyio.run(main,parser.parse_args().catia)
