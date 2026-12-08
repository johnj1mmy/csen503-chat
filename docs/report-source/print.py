# Rebuilds ../report.pdf from report.html.  pip install playwright && playwright install chromium
import asyncio, pathlib
from playwright.async_api import async_playwright

HERE = pathlib.Path(__file__).resolve().parent

async def main():
    async with async_playwright() as p:
        browser = await p.chromium.launch()
        page = await browser.new_page()
        await page.goto((HERE / "report.html").as_uri())
        await page.wait_for_timeout(500)
        await page.pdf(path=str(HERE.parent / "report.pdf"), format="A4", print_background=True, prefer_css_page_size=True)
        await browser.close()

asyncio.run(main())
