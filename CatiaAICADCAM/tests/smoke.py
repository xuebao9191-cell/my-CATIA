"""Run with Python 3.9+ on Windows. Offline by default. --catia builds in a fresh folder."""
import argparse
import json
import math
import os
import re
import struct
import subprocess
import tempfile
from pathlib import Path

APP = Path(__file__).resolve().parents[1]
CLI, MCP = APP / 'CatiaAICADCAM.exe', APP / 'CatiaMcpServer.exe'


def fixtures(base):
    # Uncompressed 24-bit test raster, 240 x 160 pixels, one hole.
    bitmap = base / 'plate.bmp'
    pixels = bytearray()
    for y in range(160):
        for x in range(240):
            inside = 20 <= x < 220 and 20 <= y < 140 and (x-120)**2+(y-80)**2 > 18**2
            pixels += (b'\0' if inside else b'\xff') * 3
    bitmap.write_bytes(struct.pack('<2sIHHI', b'BM', len(pixels)+54, 0, 0, 54) +
                       struct.pack('<IiiHHIIiiII', 40, 240, 160, 1, 24, 0, len(pixels), 0, 0, 0, 0) + pixels)
    dxf = base / 'outline.dxf'
    dxf.write_text("0\nSECTION\n2\nENTITIES\n0\nLWPOLYLINE\n90\n6\n70\n1\n"
                   "10\n0\n20\n0\n10\n100\n20\n0\n10\n100\n20\n40\n10\n60\n20\n40\n"
                   "10\n60\n20\n80\n10\n0\n20\n80\n0\nCIRCLE\n10\n20\n20\n30\n40\n5\n0\nENDSEC\n0\nEOF\n",
                   encoding='ascii')
    return bitmap, dxf


def cli(output, *args, fail=False):
    result = subprocess.run([CLI, *args, '--outdir', output], timeout=360)
    log = (output/'cli_run.log').read_text(encoding='utf-8-sig')
    assert (result.returncode != 0) == fail, (args, log)
    assert ('CLI_RESULT_ERR' if fail else ('CLI_CHECK_OK' if '--check' in args else 'CLI_RESULT_OK')) in log, log
    print(output.name, next(x[:220] for x in log.splitlines() if x.startswith('CLI_')), flush=True)
    return log


def rpc(calls, flags=()):
    payload = ''.join(json.dumps(dict(jsonrpc='2.0', id=i, method=method, params=params)) + '\n'
                      for i, (method, params) in enumerate(calls))
    result = subprocess.run([MCP, *flags], input=payload, capture_output=True, encoding='utf-8', timeout=360, check=True)
    responses = [json.loads(line) for line in result.stdout.splitlines()]
    assert len(responses) == len(calls), result.stderr
    assert [r['id'] for r in responses] == list(range(len(calls))), responses
    return [r['result'] for r in responses]


def call(name, **kwargs):
    return 'tools/call', {'name': name, 'arguments': kwargs}


def payload(result):
    assert not result.get('isError'), result
    return json.loads(result['content'][0]['text'])


def offline(base):
    bitmap, dxf = fixtures(base)
    for path in sorted((APP/'presets').glob('*.json')):
        cli(base/path.stem, '--run-json', path, '--check')
    for path in sorted((APP/'examples').glob('*.csv')):
        cli(base/path.stem, '--run-csv', path, '--check')
    cli(base/'raster', '--run-image', bitmap, '--check')
    cli(base/'dxf', '--run-dxf', dxf, '--check')
    cli(base/'text', '--run-text', '直径90厚15的法兰，圆周均布6个直径8通孔，分度圆68', '--check')
    cli(base/'negative', '--run-dxf', dxf, '--thick', '-1', '--check', fail=True)
    template = '06_surface_two_panel_wing'
    for i, (header, rows, error) in enumerate([
        ('tip_span', 'Wing,2400', 'break_span'), ('tip_span', 'Wing,6100\n' + template + ',wing,6200', '重复'),
        ('bad_dim', 'Wing,5', 'bad_dim'), ('tip_chord', 'Wing,0', 'tip_chord'), ('tip_span', 'Wing,abc', 'tip_span'),
        ('tip_span,tip_span', 'Wing,2,3', '重复'), ('tip_span', '../other,6000', '路径'),
        ('tip_span', 'Wing,6000\n' + template + ',Wing2,1000', '第 3 行')
    ]):
        csv = base / ('invalid%d.csv' % i)
        csv.write_text('template,part_name,'+header+'\n'+template+','+rows+'\n', encoding='utf-8-sig')
        assert error in cli(base/csv.stem, '--run-csv', csv, fail=True)
    res = rpc([('initialize', {}), ('tools/list', {}), call('catia_list_templates'),
               call('catia_build_from_template', template=template, part_name='Demo', parameters_mm={'tip_span': 6600}, check_only=True),
               call('catia_build_from_template', template=template, part_name='Demo', parameters_mm={'tip_span': 10}, check_only=True),
               call('catia_run_catscript')])
    assert 'catia_run_catscript' not in {t['name'] for t in res[1]['tools']}
    assert template in {t['template'] for t in payload(res[2])['templates']}
    dims = payload(res[3])['parameters_mm']
    assert dims['tip_span'] == 6600 and dims['tip_chord'] == 800
    assert res[4]['isError'] and res[5]['isError']
    assert not list(base.rglob('*.CATPart'))
    print('Offline validation passed', flush=True)


def live(base):
    bitmap, dxf = fixtures(base)
    for prefix in ('01', '02', '03', '04'):
        path = next((APP/'presets').glob(prefix + '_*.json'))
        out = base / path.stem
        log = cli(out, '--run-json', path, '--part-only')
        assert len(list(out.glob('*.CATPart'))) == 1 and not list(out.glob('*.nc')) and not list(out.glob('*.CATProcess'))
        if prefix == '04':
            assert 'AreaM2=12.38484' in log
            assert abs(payload(rpc([call('catia_measure_part')])[0])['surface_area_mm2'] - 12384844) < 4
    log = cli(base/'dxf', '--run-dxf', dxf, '--thick', '10', '--part-only')
    volume = float(re.search(r'Volume=([0-9.]+)', log).group(1))
    assert abs(volume - (6400 - math.pi*25)*10) < .1, volume
    log = cli(base/'raster', '--run-image', bitmap, '--len', '100', '--thick', '10', '--part-only')
    assert (base/'raster'/'img_overlay.png').stat().st_size > 0
    assert 'hole' in log
    res = rpc([call('catia_build_from_text', description='直径90厚15的法兰，圆周均布6个直径8通孔，分度圆68',
                    output_dir=str(base/'text')), call('catia_measure_part'),
               call('catia_export_cad', format='stp', output_path=str(base/'text'/'flange.stp'))])
    built, measured, exported = map(payload, res)
    assert measured['feature_count'] == 7 and abs(measured['volume_mm3'] - (45**2 - 6*4**2)*math.pi*15) < .1, measured
    assert built['measured_volume_mm3'] == measured['volume_mm3'] and exported['file_size_bytes'] > 0
    print('CATIA regression passed', flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--catia', type=Path, help='new output directory for CATIA tests')
    options = parser.parse_args()
    if options.catia:
        dst = options.catia.resolve()
        dst.mkdir(parents=True, exist_ok=False)
        live(dst)
    else:
        with tempfile.TemporaryDirectory(prefix='workbench-tests-') as tmp:
            offline(Path(tmp))
