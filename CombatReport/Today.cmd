@echo off
ruby "%~dp0report.rb" --open
if errorlevel 1 pause
