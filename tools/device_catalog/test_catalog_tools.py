"""Offline checks for public URL classification and archive import boundaries. No network."""
import unittest
from crawl import Robots, canonical, model_from_url
from import_psref_books import model_bookmark, device_kind


class CatalogToolsTests(unittest.TestCase):
    def test_grouped_user_agents_and_more_specific_groups_preserve_policy(self):
        grouped = Robots('User-agent: *\nUser-agent: Googlebot\nUser-agent: Otherbot\nDisallow: /private/\nCrawl-delay: 120\n')
        self.assertFalse(grouped.allowed('https://manufacturer.invalid/private/manual'))
        self.assertEqual(120, grouped.delay)
        specific = Robots('User-agent: *\nDisallow: /\n\nUser-agent: TechForgeCatalogResearch\nAllow: /public/\nDisallow: /private/\n')
        self.assertTrue(specific.allowed('https://manufacturer.invalid/public/manual'))
        self.assertFalse(specific.allowed('https://manufacturer.invalid/private/manual'))

    def test_robots_uses_longest_match_and_explicit_allow(self):
        rules = Robots('User-agent: *\nDisallow: /private/\nAllow: /private/public/\nDisallow: /*?secret=*\n')
        self.assertFalse(rules.allowed('https://manufacturer.invalid/private/manual.pdf'))
        self.assertTrue(rules.allowed('https://manufacturer.invalid/private/public/manual.pdf'))
        self.assertFalse(rules.allowed('https://manufacturer.invalid/manual?secret=hidden'))
        self.assertFalse(Robots('', False).allowed('https://manufacturer.invalid/'))

    def test_canonical_rejects_non_https_credentials_and_nonstandard_ports(self):
        for uri in ['http://example.invalid/', 'https://name:password@example.invalid/', 'file:///manual.pdf', 'https://example.invalid:8443/']:
            with self.subTest(uri=uri), self.assertRaises(ValueError):
                canonical(uri)
        self.assertEqual('https://example.invalid/a/b', canonical('https://example.invalid/a//b#page=5'))

    def test_products_require_source_taxonomy_and_exclude_peripherals(self):
        self.assertEqual('Notebook', model_from_url('HP', 'https://support.hp.com/us-en/product/hp-elitebook-840-g5-notebook-pc/000')[1])
        self.assertIsNone(model_from_url('HP', 'https://support.hp.com/us-en/product/hp-laserjet-pavilion-printer/000'))
        self.assertIsNone(model_from_url('Dell', 'https://www.dell.com/support/drivers/supportedos/dell-u2723qe-monitor'))
        self.assertEqual('Notebook', model_from_url('Dell', 'https://www.dell.com/support/home/en-us/drivers/supportedos/latitude-5440-laptop')[1])
        self.assertIsNone(model_from_url('ASUS', 'https://www.asus.com/us/laptops/for-home/all-series/'))

    def test_archive_groups_accessories_and_photos_are_not_device_identities(self):
        for title in ['ThinkPad X230 Accessories', 'ThinkPad T420 photography - withdrawn', 'ThinkPad R40e, R40', 'ThinkPad 3xx Series', 'ThinkBook Plus']:
            self.assertFalse(model_bookmark(title), title)
        self.assertTrue(model_bookmark('ThinkPad T430 2349 (Onsite)'))
        self.assertTrue(model_bookmark('IBM ThinkCentre M50 (8185) - withdrawn'))
        self.assertEqual('Desktop', device_kind('IBM ThinkCentre M50 (8185)'))
        self.assertEqual('Workstation', device_kind('ThinkStation P3 Tower'))
        self.assertEqual('AllInOne', device_kind('ThinkCentre neo 50a AIO'))


if __name__ == '__main__':
    unittest.main()
