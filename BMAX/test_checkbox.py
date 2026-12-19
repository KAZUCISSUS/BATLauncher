import unittest
from unittest.mock import AsyncMock, patch
import agent


class CheckboxTests(unittest.IsolatedAsyncioTestCase):
    async def test_overlay_native_click(self):
        loc = AsyncMock()
        loc.is_checked.return_value = False
        loc.is_enabled.return_value = True
        state = AsyncMock()
        async def native_click(js):
            assert "el.click()" in js and "el.checked =" not in js
            loc.is_checked.return_value = True
        loc.evaluate.side_effect = native_click
        async def expect_checked(checked, timeout):
            self.assertEqual(await loc.is_checked(), checked)
        state.to_be_checked.side_effect = expect_checked
        with patch("agent.find_checkbox", return_value=loc), patch("playwright.async_api.expect", return_value=state):
            await agent.check_control(None, "Expert+", True)
        loc.evaluate.assert_awaited_once()
        loc.set_checked.assert_not_awaited()
        state.to_be_checked.assert_awaited_once_with(checked=True, timeout=5000)

    async def test_disabled_refuses_click(self):
        loc = AsyncMock()
        loc.is_checked.return_value = False
        loc.is_enabled.return_value = False
        with patch("agent.find_checkbox", return_value=loc):
            with self.assertRaises(RuntimeError):
                await agent.check_control(None, "Expert+", True)
        loc.evaluate.assert_not_awaited()
