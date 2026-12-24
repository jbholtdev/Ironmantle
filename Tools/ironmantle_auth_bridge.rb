#!/usr/bin/env ruby
# frozen_string_literal: true

require 'json'
require 'optparse'
require 'openssl'
require 'socket'

options = {
  lich_root: nil,
  account: nil,
  password: nil,
  password_stdin: false,
  character: nil,
  game_code: nil
}

parser = OptionParser.new do |opts|
  opts.on('--lich-root PATH') { |value| options[:lich_root] = value }
  opts.on('--account ACCOUNT') { |value| options[:account] = value }
  opts.on('--password PASSWORD') { |value| options[:password] = value }
  opts.on('--password-stdin') { options[:password_stdin] = true }
  opts.on('--character CHARACTER') { |value| options[:character] = value }
  opts.on('--game-code GAME') { |value| options[:game_code] = value }
end

command = ARGV.shift
parser.parse!(ARGV)

unless options[:lich_root]
  abort(JSON.generate({ ok: false, error: 'Missing --lich-root.' }))
end

LICH_DIR = File.expand_path(options[:lich_root]) unless defined?(LICH_DIR)
DATA_DIR = File.join(LICH_DIR, 'data') unless defined?(DATA_DIR)

module Lich
  def self.log(message)
    $stderr.puts(message)
  end

  module Common
    module Account
      class << self
        attr_accessor :name, :game_code, :character, :subscription, :members
      end
    end
  end
end

require File.join(LICH_DIR, 'lib', 'common', 'authentication', 'eaccess.rb')
require File.join(LICH_DIR, 'lib', 'common', 'authentication', 'authenticator.rb')

def normalize_account(account)
  account.to_s.upcase
end

def normalize_characters(rows)
  rows.map do |row|
    {
      characterCode: row[:char_code],
      characterName: row[:char_name],
      gameCode: row[:game_code],
      gameName: row[:game_name]
    }
  end
end

def normalize_launch_info(result)
  {
    characterName: result['character'] || result[:character],
    gameCode: result['game'] || result[:game],
    gameName: result['fullgamename'] || result[:fullgamename] || result['game'] || result[:game],
    loginKey: result['key'] || result[:key],
    rawGameHost: result['gamehost'] || result[:gamehost],
    rawGamePort: (result['gameport'] || result[:gameport]).to_i
  }
end

begin
  account = normalize_account(options[:account])
  password = options[:password_stdin] ? STDIN.read.to_s : options[:password].to_s

  case command
  when 'list-characters'
    result = Lich::Common::Authentication.authenticate(
      account: account,
      password: password,
      legacy: true
    )

    puts JSON.generate(
      ok: true,
      characters: normalize_characters(result)
    )
  when 'launch-info'
    result = Lich::Common::Authentication.authenticate(
      account: account,
      password: password,
      character: options[:character],
      game_code: options[:game_code]
    )

    puts JSON.generate(
      ok: true,
      launchInfo: normalize_launch_info(result)
    )
  else
    puts JSON.generate(ok: false, error: "Unknown command '#{command}'.")
    exit 1
  end
rescue StandardError => e
  puts JSON.generate(ok: false, error: "#{e.class}: #{e.message}")
  exit 1
end
