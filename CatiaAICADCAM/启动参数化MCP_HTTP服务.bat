@echo off
chcp 65001 >nul
title CATIA Parametric MCP (Streamable HTTP :8766)
"%~dp0CatiaParametricMcp.exe" --http --port 8766
pause
