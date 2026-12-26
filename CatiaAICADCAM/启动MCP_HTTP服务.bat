@echo off
chcp 65001 >nul
title CATIA V5 MCP Server (Streamable HTTP :8765)
"%~dp0CatiaMcpServer.exe" --http --port 8765
pause
