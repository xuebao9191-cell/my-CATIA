# /// script
# requires-python = ">=3.10"
# dependencies = ["mcp==1.30.0"]
# ///
"""Local example using the official MCP client. Run without --build/--source for an offline preview."""
import argparse
import base64
import json
from datetime import datetime, timedelta
from pathlib import Path

import anyio
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

APP = Path(__file__).resolve().parents[1]
WING = '06_surface_two_panel_wing'
SEAT = '05_surface_seat'


async def execute(options):
    directory = options.out.resolve()
    directory.mkdir(parents=True, exist_ok=False)
    exe = APP / 'CatiaParametricMcp.exe'
    server = StdioServerParameters(command=str(exe))
    async with stdio_client(server) as streams, ClientSession(*streams) as session:
        hello = await session.initialize()
        print(f'{hello.serverInfo.name} {hello.serverInfo.version}   {directory}')
        available = {t.name for t in (await session.list_tools()).tools}

        async def request(tool, filename, **kwargs):
            name = 'catia_param_' + tool
            if name not in available:
                raise RuntimeError('服务缺少工具 ' + name)
            result = await session.call_tool(name, kwargs, read_timeout_seconds=timedelta(minutes=10))
            if result.isError:
                raise RuntimeError(result.content[0].text)
            data = result.structuredContent or json.loads(result.content[0].text)
            with (directory / (filename + '.json')).open('x', encoding='utf-8') as file:
                json.dump(data, file, indent=2, ensure_ascii=False)
            for item in result.content:
                if item.type == 'image' and item.mimeType == 'image/png':
                    with (directory / (filename + '.png')).open('xb') as file:
                        file.write(base64.b64decode(item.data, validate=True))
            print('完成', name, '→', filename)
            return data

        values = dict(options.dimensions)
        if options.source:
            source = str(options.source.resolve(strict=True))
            await request('inspect', '01_original', source_path=source)
            if options.derive:
                record = await request('derive', '02_derived', source_path=source, part_name=options.name,
                                       parameters_mm=values, output_dir=str(directory))
                await request('compare', '03_comparison', before_path=source, after_path=record['part_path'])
                source = record['part_path']
        else:
            args = dict(template=options.template, part_name=options.name, parameters_mm=values)
            await request('templates', '00_templates')
            await request('validate', '01_check', output_dir=str(directory), **args)
            await request('preview', '02_preview', **args)
            if not options.build:
                print('已离线校验并生成轮廓图，未启动 CATIA。')
                return
            record = await request('build', '03_build', output_dir=str(directory), **args)
            source = record['rows'][0]['part_path']
            await request('inspect', '04_inspect', source_path=source)

        await request('view', '05_view', source_path=source, view=options.view)
        print('已核实', source)


def dimension(text):
    try:
        key, value = text.split('=', 1)
        return key.strip(), float(value)
    except ValueError as error:
        raise argparse.ArgumentTypeError('请填写 参数名=毫米数值') from error


def main():
    parser = argparse.ArgumentParser(description='CATIA 参数化 MCP 示例客户端。默认只离线预览。')
    parser.add_argument('--template', help=f'模板 ID。例如 {WING} 或 {SEAT}')
    parser.add_argument('--source', type=Path, help='已保存的工作台零件，默认读取尺寸和实际视图')
    parser.add_argument('--set', action='append', type=dimension, dest='dimensions', default=[], metavar='KEY=MM')
    parser.add_argument('--name', default='Demo', help='新零件名，不含扩展名')
    parser.add_argument('--view', default='isometric', choices=['isometric','front','back','top','bottom','left','right','saved'])
    parser.add_argument('--out', type=Path, default=APP/'output'/'demo'/datetime.now().strftime('%Y%m%d-%H%M%S-%f'),
                        help='新的结果文件夹，不得已存在')
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument('--build', action='store_true', help='校验后在 CATIA 中新建零件')
    modes.add_argument('--derive', action='store_true', help='配合 --source 和 --set，在 CATIA 副本上改参另存')
    options = parser.parse_args()
    if len(dict(options.dimensions)) != len(options.dimensions):
        parser.error('同一参数只能填写一次。')
    if options.source and (options.template or options.build):
        parser.error('现有零件不能与模板建模选项混用。')
    if options.derive and not (options.source and options.dimensions):
        parser.error('--derive 需要 --source 和至少一个 --set。')
    if options.source and options.dimensions and not options.derive:
        parser.error('修改现有零件的副本时需要显式写 --derive。')
    if options.out.exists():
        parser.error('输出文件夹已存在，请换一个新路径。')
    options.template = options.template or WING
    anyio.run(execute, options)


if __name__ == '__main__':
    main()
